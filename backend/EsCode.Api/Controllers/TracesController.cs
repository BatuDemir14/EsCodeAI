using EsCode.Application.Interfaces;
using EsCode.Application.Models.Observability;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>
/// Turn traces and session exports (issue #59). Read-only; traces are written by the agent loop itself. Like every
/// <c>/api</c> route these need the per-launch bearer token.
/// </summary>
[ApiController]
[Route("api/chat")]
public sealed class TracesController : ControllerBase
{
    private readonly ITurnTraceRepository _traces;
    private readonly ITurnTraceSink _sink;
    private readonly ISessionExportService _export;
    private readonly IChatRepository _chats;

    public TracesController(ITurnTraceRepository traces, ITurnTraceSink sink, ISessionExportService export, IChatRepository chats)
    {
        _traces = traces;
        _sink = sink;
        _export = export;
        _chats = chats;
    }

    /// <summary>The trace of the turn behind a message (assistant message, or the user message that started it); 404 when none is stored.</summary>
    [HttpGet("messages/{messageId}/trace")]
    public async Task<ActionResult<TurnTraceRecord>> GetMessageTrace(string messageId, CancellationToken ct)
    {
        // A turn that just ended may still be in the write queue.
        await _sink.FlushAsync(ct);
        var trace = await _traces.GetByMessageAsync(messageId, ct);
        return trace is null ? NotFound() : Ok(trace);
    }

    /// <summary>Summaries of a session's traces, oldest first.</summary>
    [HttpGet("sessions/{id}/traces")]
    public async Task<ActionResult<List<TurnTraceSummary>>> GetSessionTraces(string id, CancellationToken ct)
    {
        if (await _chats.GetSessionAsync(id, ct) is null) return NotFound();
        await _sink.FlushAsync(ct);
        var list = await _traces.GetBySessionAsync(id, ct);
        return Ok(list.Select(t => new TurnTraceSummary(
            t.Id, t.UserMessageId, t.AssistantMessageId, t.StartedAtUtc, t.DurationMs, t.Outcome, t.StopReason, t.ModelId,
            t.ModelCalls.Count, t.ToolCalls.Count, t.PromptTokens, t.CompletionTokens, t.EstimatedCostUsd)).ToList());
    }

    /// <summary>The redacted export of a session as JSON and Markdown text; the app saves the one the user picks.</summary>
    [HttpGet("sessions/{id}/export")]
    public async Task<ActionResult<SessionExportFiles>> ExportSession(string id, CancellationToken ct)
    {
        await _sink.FlushAsync(ct);
        var files = await _export.ExportAsync(id, ct);
        return files is null ? NotFound() : Ok(files);
    }
}
