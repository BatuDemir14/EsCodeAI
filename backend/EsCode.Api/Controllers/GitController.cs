using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>
/// Git for one folder. Every action takes either <c>workspacePath</c> or <c>workspaceId</c> + <c>rootId</c>, so
/// each root of a workspace is a separate repository: nothing done in one root touches another.
/// </summary>
[ApiController]
[Route("api")]
[WorkspaceTargetErrors]
public sealed class GitController : ControllerBase
{
    private readonly IGitService _gitService;
    private readonly IAgentOrchestrator _orchestrator;
    private readonly WorkspaceRootResolver _roots;

    public GitController(
        IGitService gitService,
        IAgentOrchestrator orchestrator,
        WorkspaceRootResolver roots)
    {
        _gitService = gitService;
        _orchestrator = orchestrator;
        _roots = roots;
    }

    [HttpGet("git/status")]
    public async Task<ActionResult<GitStatusSummary>> GetGitStatus(
        [FromQuery] string? workspacePath,
        [FromQuery] string? workspaceId,
        [FromQuery] string? rootId,
        CancellationToken ct)
        => Ok(await _gitService.GetStatusAsync(await _roots.ResolvePathAsync(workspacePath, workspaceId, rootId, ct), ct));

    /// <summary>
    /// Git state of every root of a workspace, in root order. A root that is not a repository (or whose folder
    /// is gone) is reported with <c>isRepo: false</c> instead of failing the request. Only the repository at the
    /// root itself is tracked; repositories nested in sub-folders are not listed separately.
    /// </summary>
    [HttpGet("git/status-all")]
    public async Task<ActionResult<List<GitRootStatusDto>>> GetStatusAll([FromQuery] string? workspaceId, CancellationToken ct)
    {
        var workspace = await _roots.LoadAsync(workspaceId, ct);
        var result = new List<GitRootStatusDto>();
        foreach (var root in workspace.Roots)
        {
            var status = await _gitService.GetStatusAsync(root.Path, ct);
            var remoteUrl = status.IsGitRepo ? await _gitService.GetRemoteUrlAsync(root.Path, ct) : string.Empty;
            result.Add(new GitRootStatusDto(
                root.Id,
                root.Name,
                root.Path,
                status.IsGitRepo,
                status.CurrentBranch,
                status.Ahead,
                status.Behind,
                status.Changes,
                status.Branches,
                status.RecentCommits,
                remoteUrl));
        }
        return Ok(result);
    }

    [HttpGet("git/diff")]
    public async Task<IActionResult> GetGitDiff(
        [FromQuery] string? workspacePath,
        [FromQuery] string? path,
        [FromQuery] bool staged = false,
        [FromQuery] string? workspaceId = null,
        [FromQuery] string? rootId = null,
        CancellationToken ct = default)
        => Ok(new { diff = await _gitService.GetDiffAsync(await _roots.ResolvePathAsync(workspacePath, workspaceId, rootId, ct), path, staged, ct) });

    /// <summary>The git version of a file for the left side of the Git panel's diff view (index, or HEAD when staged).</summary>
    [HttpGet("git/base-file")]
    public async Task<IActionResult> GetBaseFile(
        [FromQuery] string? workspacePath,
        [FromQuery] string path,
        [FromQuery] bool staged = false,
        [FromQuery] string? workspaceId = null,
        [FromQuery] string? rootId = null,
        CancellationToken ct = default)
        => Ok(new { content = await _gitService.GetFileAtBaseAsync(await _roots.ResolvePathAsync(workspacePath, workspaceId, rootId, ct), path, staged, ct) });

    [HttpPost("git/stage")]
    public async Task<IActionResult> Stage([FromBody] GitFileActionDto dto, CancellationToken ct)
    {
        await _gitService.StageAsync(await _roots.ResolvePathAsync(dto, ct), dto.Path, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/stage-all")]
    public async Task<IActionResult> StageAll([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        await _gitService.StageAllAsync(await _roots.ResolvePathAsync(dto, ct), ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/unstage")]
    public async Task<IActionResult> Unstage([FromBody] GitFileActionDto dto, CancellationToken ct)
    {
        await _gitService.UnstageAsync(await _roots.ResolvePathAsync(dto, ct), dto.Path, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/discard")]
    public async Task<IActionResult> Discard([FromBody] GitFileActionDto dto, CancellationToken ct)
    {
        await _gitService.DiscardChangesAsync(await _roots.ResolvePathAsync(dto, ct), dto.Path, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/commit")]
    public async Task<IActionResult> Commit([FromBody] GitCommitDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.CommitAsync(await _roots.ResolvePathAsync(dto, ct), dto.Message, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/generate-commit-message")]
    [BadRequestOnError]
    public async Task<IActionResult> GenerateCommitMessage([FromBody] GenerateCommitMsgDto dto, CancellationToken ct)
    {
        var message = await _orchestrator.GenerateCommitMessageAsync(await _roots.ResolvePathAsync(dto, ct), dto.ProviderId, dto.ModelId, ct);
        return Ok(new { message });
    }

    [HttpPost("git/checkout")]
    public async Task<IActionResult> Checkout([FromBody] GitBranchDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.CheckoutBranchAsync(await _roots.ResolvePathAsync(dto, ct), dto.BranchName, dto.CreateNew, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/push")]
    public async Task<IActionResult> Push([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.PushAsync(await _roots.ResolvePathAsync(dto, ct), ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/pull")]
    public async Task<IActionResult> Pull([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.PullAsync(await _roots.ResolvePathAsync(dto, ct), ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/fetch")]
    public async Task<IActionResult> Fetch([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.FetchAsync(await _roots.ResolvePathAsync(dto, ct), ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpGet("git/remote")]
    public async Task<IActionResult> GetRemote(
        [FromQuery] string? workspacePath,
        [FromQuery] string? workspaceId,
        [FromQuery] string? rootId,
        CancellationToken ct)
        => Ok(new { remoteUrl = await _gitService.GetRemoteUrlAsync(await _roots.ResolvePathAsync(workspacePath, workspaceId, rootId, ct), ct) });

    [HttpPost("git/remote")]
    public async Task<IActionResult> SetRemote([FromBody] GitRemoteDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.SetRemoteAsync(await _roots.ResolvePathAsync(dto, ct), dto.RemoteUrl, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/stash")]
    public async Task<IActionResult> Stash([FromBody] GitStashDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.StashAsync(await _roots.ResolvePathAsync(dto, ct), dto.Message, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/stash-pop")]
    public async Task<IActionResult> StashPop([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.StashPopAsync(await _roots.ResolvePathAsync(dto, ct), ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/init")]
    public async Task<IActionResult> Init([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.InitRepoAsync(await _roots.ResolvePathAsync(dto, ct), ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }
}
