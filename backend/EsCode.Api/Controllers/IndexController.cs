using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>
/// The code graph index, one per workspace root. Builds are queued and run in the background; the status
/// endpoint reports progress. Index files live in the application data directory, never in the project.
/// </summary>
[ApiController]
[Route("api/index")]
[WorkspaceTargetErrors]
public sealed class IndexController : ControllerBase
{
    private readonly ICodeIndexService _index;
    private readonly WorkspaceRootResolver _roots;

    public IndexController(ICodeIndexService index, WorkspaceRootResolver roots)
    {
        _index = index;
        _roots = roots;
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
