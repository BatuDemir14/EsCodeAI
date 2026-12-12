using System.Diagnostics;
using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

[ApiController]
[Route("api/chat")]
public sealed class ChatController : ControllerBase
{
    private readonly IAgentOrchestrator _orchestrator;
    private readonly IChatRepository _chatRepository;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const long MicroBatchWindowMs = 25;

    public ChatController(IAgentOrchestrator orchestrator, IChatRepository chatRepository)
    {
        _orchestrator = orchestrator;
        _chatRepository = chatRepository;
    }

    [HttpGet("sessions")]
    public async Task<ActionResult<List<ChatSession>>> GetSessions([FromQuery] string? workspacePath, CancellationToken ct)
        => Ok(await _chatRepository.GetSessionsAsync(workspacePath, ct));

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
        await _chatRepository.DeleteSessionAsync(id, ct);
        return NoContent();
    }

    [HttpPost("stream")]
    public async Task StreamTurn([FromBody] ChatTurnRequest request, CancellationToken ct)
    {
        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";

        var pendingDelta = new StringBuilder();
        var pendingReasoning = new StringBuilder();
        var batchClock = Stopwatch.StartNew();

        async Task FlushPendingTextBuffersAsync(CancellationToken token)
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

        try
        {
            await foreach (var evt in _orchestrator.RunChatTurnAsync(request, ct))
            {
                if (evt.Type == "reasoning" && !string.IsNullOrEmpty(evt.Text))
                {
                    pendingReasoning.Append(evt.Text);
                    if (batchClock.ElapsedMilliseconds >= MicroBatchWindowMs || pendingReasoning.Length >= 180)
                    {
                        await FlushPendingTextBuffersAsync(ct);
                    }
                    continue;
                }

                if (evt.Type == "delta" && !string.IsNullOrEmpty(evt.Text))
                {
                    pendingDelta.Append(evt.Text);
                    if (batchClock.ElapsedMilliseconds >= MicroBatchWindowMs || pendingDelta.Length >= 180)
                    {
                        await FlushPendingTextBuffersAsync(ct);
                    }
                    continue;
                }

                // Lifecycle/state events always flush buffered text first, then send immediately
                await FlushPendingTextBuffersAsync(ct);
                var json = JsonSerializer.Serialize(evt, JsonOpts);
                await Response.WriteAsync($"data: {json}\n\n", ct);
                await Response.Body.FlushAsync(ct);
            }

            await FlushPendingTextBuffersAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Client cancelled stream via Stop button
        }
        catch (Exception ex)
        {
            var errEvt = new AgentStreamEvent("error", Text: ex.Message);
            var json = JsonSerializer.Serialize(errEvt, JsonOpts);
            await Response.WriteAsync($"data: {json}\n\n", CancellationToken.None);
            await Response.Body.FlushAsync(CancellationToken.None);
        }
    }

    [HttpPost("inline-edit")]
    public async Task<ActionResult<InlineEditResponse>> InlineEdit([FromBody] InlineEditRequest request, CancellationToken ct)
        => Ok(await _orchestrator.RunInlineEditAsync(request, ct));
}
