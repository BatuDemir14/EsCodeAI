using System.Text.Json;
using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>
/// The code graph index: one index per root folder, queried together as one graph per workspace. Builds are
/// queued and run in the background; the status endpoint reports progress. Index files live in the application data directory, never in the project.
/// </summary>
[ApiController]
[Route("api/index")]
[WorkspaceTargetErrors]
public sealed class IndexController : ControllerBase
{
    private readonly ICodeIndexService _index;
    private readonly WorkspaceRootResolver _roots;
    private readonly ICodeGraphAskService _ask;

    public IndexController(ICodeIndexService index, WorkspaceRootResolver roots, ICodeGraphAskService ask)
    {
        _index = index;
        _roots = roots;
        _ask = ask;
    }

    /// <summary>Queues a build of every targeted root and returns their status at once (<c>202</c>).</summary>
    [HttpPost("build")]
    public async Task<ActionResult<List<IndexRootStatusDto>>> Build([FromBody] IndexTargetDto dto, CancellationToken ct)
    {
        var roots = await ResolveAsync(dto.WorkspacePath, dto.WorkspaceId, dto.RootId, ct);
        foreach (var root in roots)
        {
            if (!_index.RequestBuild(root.Path, dto.Force))
            {
                return NotFound(new ApiError($"Folder not found: {root.Path}"));
            }
        }

        return Accepted(roots.Select(Describe).ToList());
    }

    [HttpGet("status")]
    public async Task<ActionResult<List<IndexRootStatusDto>>> Status(
        [FromQuery] string? workspacePath,
        [FromQuery] string? workspaceId,
        [FromQuery] string? rootId,
        CancellationToken ct)
        => Ok((await ResolveAsync(workspacePath, workspaceId, rootId, ct)).Select(Describe).ToList());

    /// <summary>Cancels running builds of the targeted roots and deletes their indexes.</summary>
    [HttpDelete("")]
    public async Task<ActionResult<List<IndexRootStatusDto>>> Delete(
        [FromQuery] string? workspacePath,
        [FromQuery] string? workspaceId,
        [FromQuery] string? rootId,
        CancellationToken ct)
    {
        var roots = await ResolveAsync(workspacePath, workspaceId, rootId, ct);
        foreach (var root in roots)
        {
            await _index.DeleteAsync(root.Path, ct);
        }

        return Ok(roots.Select(Describe).ToList());
    }

    /// <summary>
    /// The layered sub-graph around a concept or symbol (<paramref name="query"/>) or around one file
    /// (<paramref name="nodeId"/>, <c>rootName:path</c>), over all indexed roots of the target taken as one
    /// graph. Read-only; depth and node count are clamped (see <see cref="CodeGraphQuery"/>).
    /// </summary>
    [HttpGet("graph")]
    public async Task<ActionResult<CodeGraphResult>> Graph(
        [FromQuery] string? workspacePath,
        [FromQuery] string? workspaceId,
        [FromQuery] string? query,
        [FromQuery] string? nodeId,
        [FromQuery] int? depth,
        [FromQuery] int? maxNodes,
        [FromQuery] string? direction,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(nodeId))
        {
            return BadRequest(new ApiError("query or nodeId is required."));
        }

        var roots = await ResolveAsync(workspacePath, workspaceId, rootId: null, ct);
        return Ok(_index.QueryGraph(roots, new CodeGraphQuery(
            query,
            nodeId,
            depth ?? CodeGraphQuery.DefaultDepth,
            maxNodes ?? CodeGraphQuery.DefaultMaxNodes,
            string.IsNullOrWhiteSpace(direction) ? CodeGraphQuery.DirectionBoth : direction)));
    }

    /// <summary>
    /// Answers a question about the graph around the selected file (<c>nodeId</c>) or the search on screen
    /// (<c>query</c>) with the chosen model. Read-only: reads the index and source files and calls the model once,
    /// without tools. Expected failures (no index, no model, model offline) come back as <c>200</c> with a status
    /// and a Turkish message; see <see cref="CodeGraphAskStatus"/>.
    /// </summary>
    [HttpPost("graph/ask")]
    public async Task<ActionResult<CodeGraphAskResponse>> Ask([FromBody] CodeGraphAskDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.Question))
        {
            return BadRequest(new ApiError("question is required."));
        }

        var roots = await ResolveAsync(dto.WorkspacePath, dto.WorkspaceId, rootId: null, ct);
        return Ok(await _ask.AskAsync(roots, ToRequest(dto), onEvent: null, ct));
    }

    /// <summary>
    /// The same question as <see cref="Ask"/>, answered as server-sent events (<c>data: {json}</c>): one
    /// <c>context</c> event, <c>delta</c> events with the answer text as the model writes it, and a final <c>done</c>
    /// event with the parsed response. Closing the request cancels the model call.
    /// </summary>
    [HttpPost("graph/ask/stream")]
    public async Task AskStream([FromBody] CodeGraphAskDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.Question))
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            await Response.WriteAsJsonAsync(new ApiError("question is required."), ct);
            return;
        }

        var roots = await ResolveAsync(dto.WorkspacePath, dto.WorkspaceId, rootId: null, ct);
        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";

        async Task WriteAsync(CodeGraphAskEvent evt)
        {
            await Response.WriteAsync($"data: {JsonSerializer.Serialize(evt, StreamJson)}\n\n", ct);
            await Response.Body.FlushAsync(ct);
        }

        var response = await _ask.AskAsync(roots, ToRequest(dto), WriteAsync, ct);
        await WriteAsync(new CodeGraphAskEvent(CodeGraphAskEvent.Done, Response: response));
    }

    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web);

    private static CodeGraphAskRequest ToRequest(CodeGraphAskDto dto) => new(
        dto.Question!,
        dto.NodeId,
        dto.Query,
        dto.Depth ?? CodeGraphQuery.DefaultDepth,
        string.IsNullOrWhiteSpace(dto.Direction) ? CodeGraphQuery.DirectionBoth : dto.Direction,
        dto.ProviderId,
        dto.ModelId,
        dto.History,
        dto.ContinueFrom);

    private IndexRootStatusDto Describe(WorkspaceRoot root)
    {
        var status = _index.GetStatus(root.Path);
        return new IndexRootStatusDto(
            root.Id,
            root.Name,
            root.Path,
            status.Exists,
            status.State,
            status.FileCount,
            status.SymbolCount,
            status.EdgeCount,
            status.LastUpdatedUtc,
            status.ProgressProcessed,
            status.ProgressTotal,
            status.Error,
            status.Warning,
            status.LastRun);
    }

    /// <summary>A workspace id names its roots (all, or the one with <paramref name="rootId"/>); a plain path is one unnamed root.</summary>
    private async Task<List<WorkspaceRoot>> ResolveAsync(string? workspacePath, string? workspaceId, string? rootId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workspaceId))
        {
            if (string.IsNullOrWhiteSpace(workspacePath))
            {
                throw new ArgumentException("workspacePath or workspaceId is required.");
            }

            return [new WorkspaceRoot { Id = string.Empty, Name = Workspace.DefaultRootName(workspacePath), Path = workspacePath }];
        }

        var workspace = await _roots.LoadAsync(workspaceId, ct);
        if (string.IsNullOrWhiteSpace(rootId)) return workspace.Roots;

        return [workspace.FindRootById(rootId)
            ?? throw new KeyNotFoundException($"Root '{rootId}' not found in workspace '{workspaceId}'.")];
    }
}
