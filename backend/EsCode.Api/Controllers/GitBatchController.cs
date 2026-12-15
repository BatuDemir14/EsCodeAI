using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Domain.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>
/// The Git panel's bulk actions (several files at once) and stash management. Like <see cref="GitController"/>, every
/// action targets one root (<c>workspacePath</c> or <c>workspaceId</c> + <c>rootId</c>). A git failure is <c>400</c>
/// with git's own message in <c>error</c>; a path outside the root or a malformed stash reference is <c>400</c> too.
/// </summary>
[ApiController]
[Route("api")]
[WorkspaceTargetErrors]
public sealed class GitBatchController : ControllerBase
{
    private readonly IGitBatchService _batch;
    private readonly WorkspaceRootResolver _roots;

    public GitBatchController(IGitBatchService batch, WorkspaceRootResolver roots)
    {
        _batch = batch;
        _roots = roots;
    }

    [HttpPost("git/stage-paths")]
    public async Task<IActionResult> StagePaths([FromBody] GitPathsDto dto, CancellationToken ct)
        => Respond(await _batch.StagePathsAsync(await _roots.ResolvePathAsync(dto, ct), dto.Paths, ct));

    [HttpPost("git/unstage-paths")]
    public async Task<IActionResult> UnstagePaths([FromBody] GitPathsDto dto, CancellationToken ct)
        => Respond(await _batch.UnstagePathsAsync(await _roots.ResolvePathAsync(dto, ct), dto.Paths, ct));

    [HttpPost("git/unstage-all")]
    public async Task<IActionResult> UnstageAll([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
        => Respond(await _batch.UnstageAllAsync(await _roots.ResolvePathAsync(dto, ct), ct));

    [HttpPost("git/discard-paths")]
    public async Task<IActionResult> DiscardPaths([FromBody] GitDiscardPathsDto dto, CancellationToken ct)
        => Respond(await _batch.DiscardPathsAsync(await _roots.ResolvePathAsync(dto, ct), dto.Paths, dto.DeleteUntracked, ct));

    [HttpPost("git/stash-paths")]
    public async Task<IActionResult> StashPaths([FromBody] GitStashPathsDto dto, CancellationToken ct)
        => Respond(await _batch.StashPathsAsync(await _roots.ResolvePathAsync(dto, ct), dto.Paths, dto.Message, ct));

    [HttpGet("git/stashes")]
    public async Task<ActionResult<IReadOnlyList<GitStashEntry>>> ListStashes(
        [FromQuery] string? workspacePath,
        [FromQuery] string? workspaceId,
        [FromQuery] string? rootId,
        CancellationToken ct)
        => Ok(await _batch.ListStashesAsync(await _roots.ResolvePathAsync(workspacePath, workspaceId, rootId, ct), ct));

    [HttpPost("git/stashes/apply")]
    public async Task<IActionResult> ApplyStash([FromBody] GitStashRefDto dto, CancellationToken ct)
        => Respond(await _batch.ApplyStashAsync(await _roots.ResolvePathAsync(dto, ct), dto.StashRef, ct));

    [HttpPost("git/stashes/pop")]
    public async Task<IActionResult> PopStash([FromBody] GitStashRefDto dto, CancellationToken ct)
        => Respond(await _batch.PopStashAsync(await _roots.ResolvePathAsync(dto, ct), dto.StashRef, ct));

    [HttpPost("git/stashes/drop")]
    public async Task<IActionResult> DropStash([FromBody] GitStashRefDto dto, CancellationToken ct)
        => Respond(await _batch.DropStashAsync(await _roots.ResolvePathAsync(dto, ct), dto.StashRef, ct));

    private IActionResult Respond((bool Success, string Output) result)
        => result.Success ? Ok(new { success = true, output = result.Output }) : BadRequest(new { error = result.Output });
}
