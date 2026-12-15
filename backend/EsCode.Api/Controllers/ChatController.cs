using System.Diagnostics;
using System.Text;
using System.Text.Json;
using EsCode.Api.Contracts;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

[ApiController]
[Route("api/chat")]
public sealed class ChatController : ControllerBase
{
    private readonly IAgentOrchestrator _orchestrator;
    private readonly IChatRepository _chatRepository;
    private readonly ITerminalApprovalService _terminalApprovalService;
    private readonly IWebDomainApprovals _webDomainApprovals;
    private readonly IChatCompactor _chatCompactor;
    private readonly ICheckpointService _checkpointService;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const long MicroBatchWindowMs = 25;

    public ChatController(
        IAgentOrchestrator orchestrator,
        IChatRepository chatRepository,
        ITerminalApprovalService terminalApprovalService,
        IChatCompactor chatCompactor,
        ICheckpointService checkpointService,
        IWebDomainApprovals webDomainApprovals)
    {
        _webDomainApprovals = webDomainApprovals;
        _checkpointService = checkpointService;
        _chatCompactor = chatCompactor;
        _orchestrator = orchestrator;
        _chatRepository = chatRepository;
        _terminalApprovalService = terminalApprovalService;
    }

    [HttpGet("sessions")]
    public async Task<ActionResult<List<ChatSession>>> GetSessions(
        [FromQuery] string? workspacePath,
        [FromQuery] string? workspaceId,
        CancellationToken ct)
        => Ok(string.IsNullOrWhiteSpace(workspaceId)
            ? await _chatRepository.GetSessionsAsync(workspacePath, ct)
            : await _chatRepository.GetSessionsForWorkspaceAsync(workspaceId, ct));

    [HttpGet("sessions/{id}")]
    public async Task<ActionResult<ChatSession>> GetSession(string id, CancellationToken ct)
    {
        var session = await _chatRepository.GetSessionAsync(id, ct);
        return session is null ? NotFound() : Ok(session);
    }

    [HttpPost("sessions")]
    public async Task<ActionResult<ChatSession>> CreateSession([FromBody] ChatSession session, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(session.Id))
        {
            session.Id = Guid.NewGuid().ToString("N");
        }
        return Ok(await _chatRepository.CreateOrUpdateSessionAsync(session, ct));
    }

    [HttpDelete("sessions/{id}")]
    public async Task<IActionResult> DeleteSession(string id, CancellationToken ct)
    {
        await _checkpointService.DeleteForSessionAsync(id, ct);
        await _chatRepository.DeleteSessionAsync(id, ct);
        _webDomainApprovals.ForgetSession(id);
        return NoContent();
    }

    /// <summary>
    /// Stores the permission mode of a session (issue #55) without running a turn, so the picker's choice survives a
    /// reload. 400 for an unknown mode, 404 for an unknown session.
    /// </summary>
    [HttpPut("sessions/{id}/permission-mode")]
    public async Task<IActionResult> SetPermissionMode(string id, [FromBody] SessionPermissionModeDto body, CancellationToken ct)
    {
        var mode = PermissionModes.Parse(body?.Mode);
        if (mode is null) return BadRequest(new { error = "Bilinmeyen izin kipi; ask, accept_edits ya da auto olmalı." });
        var session = await _chatRepository.GetSessionAsync(id, ct);
        if (session is null) return NotFound();
        session.PermissionMode = mode;
        await _chatRepository.CreateOrUpdateSessionAsync(session, ct);
        return Ok(new { id, permissionMode = mode });
    }

    /// <summary>
    /// Summarises the oldest messages of a session now. 200 carries the outcome (compacted, nothing to compact,
    /// or failed with the session left unchanged); 404 for an unknown session, 409 while one is already running.
    /// </summary>
    [HttpPost("sessions/{id}/compact")]
    public async Task<ActionResult<ChatCompactionResult>> CompactSession(string id, CancellationToken ct)
    {
        var result = await _chatCompactor.CompactSessionAsync(id, ct);
        return result.Status switch
        {
            ChatCompactionStatus.SessionNotFound => NotFound(),
            ChatCompactionStatus.Busy => Conflict(result),
            _ => Ok(result)
        };
    }

    [HttpPost("stream")]
    public async Task StreamTurn([FromBody] ChatTurnRequest request, CancellationToken ct)
    {
        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";

        var ensuredSessionId = string.IsNullOrWhiteSpace(request.SessionId)
            ? Guid.NewGuid().ToString("N")
            : request.SessionId;
        request = request with { SessionId = ensuredSessionId };

        using var writeLock = new SemaphoreSlim(1, 1);
        var pendingDelta = new StringBuilder();
        var pendingReasoning = new StringBuilder();
        var batchClock = Stopwatch.StartNew();
        bool streamClosed = false;

        async Task FlushPendingTextBuffersLockedAsync(CancellationToken token)
        {
            bool wrote = false;
            if (pendingReasoning.Length > 0)
            {
                var rJson = JsonSerializer.Serialize(new AgentStreamEvent("reasoning", Text: pendingReasoning.ToString()), JsonOpts);
                await Response.WriteAsync($"data: {rJson}\n\n", token);
                pendingReasoning.Clear();
                wrote = true;
            }
            if (pendingDelta.Length > 0)
            {
                var dJson = JsonSerializer.Serialize(new AgentStreamEvent("delta", Text: pendingDelta.ToString()), JsonOpts);
                await Response.WriteAsync($"data: {dJson}\n\n", token);
                pendingDelta.Clear();
                wrote = true;
            }
            if (wrote)
            {
                await Response.Body.FlushAsync(token);
                batchClock.Restart();
            }
        }

        async Task EmitImmediateEventAsync(AgentStreamEvent streamEvt, CancellationToken token)
        {
            await writeLock.WaitAsync(token);
            try
            {
                if (streamClosed) return;
                await FlushPendingTextBuffersLockedAsync(token);
                var evtJson = JsonSerializer.Serialize(streamEvt, JsonOpts);
                await Response.WriteAsync($"data: {evtJson}\n\n", token);
                await Response.Body.FlushAsync(token);
            }
            finally
            {
                writeLock.Release();
            }
        }

        using var approvalSubscription = _terminalApprovalService.RegisterSessionListener(
            ensuredSessionId,
            approval =>
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await EmitImmediateEventAsync(
                            new AgentStreamEvent("terminal_approval", Approval: approval),
                            ct);
                    }
                    catch
                    {
                        // Ignore if HTTP response stream disconnected
                    }
                }, CancellationToken.None);
            });

        try
        {
            await foreach (var evt in _orchestrator.RunChatTurnAsync(request, ct))
            {
                if (evt.Type == "reasoning" && !string.IsNullOrEmpty(evt.Text))
                {
                    await writeLock.WaitAsync(ct);
                    try
                    {
                        pendingReasoning.Append(evt.Text);
                        if (batchClock.ElapsedMilliseconds >= MicroBatchWindowMs || pendingReasoning.Length >= 180)
                        {
                            await FlushPendingTextBuffersLockedAsync(ct);
                        }
                    }
                    finally
                    {
                        writeLock.Release();
                    }
                    continue;
                }

                if (evt.Type == "delta" && !string.IsNullOrEmpty(evt.Text))
                {
                    await writeLock.WaitAsync(ct);
                    try
                    {
                        pendingDelta.Append(evt.Text);
                        if (batchClock.ElapsedMilliseconds >= MicroBatchWindowMs || pendingDelta.Length >= 180)
                        {
                            await FlushPendingTextBuffersLockedAsync(ct);
                        }
                    }
                    finally
                    {
                        writeLock.Release();
                    }
                    continue;
                }

                // Lifecycle/state events always flush buffered text first, then send immediately
                await EmitImmediateEventAsync(evt, ct);
            }

            await writeLock.WaitAsync(ct);
            try
            {
                await FlushPendingTextBuffersLockedAsync(ct);
                streamClosed = true;
            }
            finally
            {
                writeLock.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // Client cancelled stream via Stop button
            streamClosed = true;
        }
        catch (Exception ex)
        {
            await writeLock.WaitAsync(CancellationToken.None);
            try
            {
                streamClosed = true;
                var error = LlmErrorPresenter.FromException(ex);
                var errEvt = new AgentStreamEvent("error", Text: error.UserMessage, Error: error);
                var json = JsonSerializer.Serialize(errEvt, JsonOpts);
                await Response.WriteAsync($"data: {json}\n\n", CancellationToken.None);
                await Response.Body.FlushAsync(CancellationToken.None);
            }
            finally
            {
                writeLock.Release();
            }
        }
    }

    [HttpPost("inline-edit")]
    public async Task<ActionResult<InlineEditResponse>> InlineEdit([FromBody] InlineEditRequest request, CancellationToken ct)
        => Ok(await _orchestrator.RunInlineEditAsync(request, ct));
}
