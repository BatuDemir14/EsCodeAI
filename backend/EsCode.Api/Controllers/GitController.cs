using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class GitController : ControllerBase
{
    private readonly IGitService _gitService;
    private readonly IAgentOrchestrator _orchestrator;

    public GitController(
        IGitService gitService,
        IAgentOrchestrator orchestrator)
    {
        _gitService = gitService;
        _orchestrator = orchestrator;
    }

    [HttpGet("git/status")]
    public async Task<ActionResult<GitStatusSummary>> GetGitStatus([FromQuery] string workspacePath, CancellationToken ct)
        => Ok(await _gitService.GetStatusAsync(workspacePath, ct));

    [HttpGet("git/diff")]
    public async Task<IActionResult> GetGitDiff(
        [FromQuery] string workspacePath,
        [FromQuery] string? path,
        [FromQuery] bool staged = false,
        CancellationToken ct = default)
        => Ok(new { diff = await _gitService.GetDiffAsync(workspacePath, path, staged, ct) });

    [HttpPost("git/stage")]
    public async Task<IActionResult> Stage([FromBody] GitFileActionDto dto, CancellationToken ct)
    {
        await _gitService.StageAsync(dto.WorkspacePath, dto.Path, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/stage-all")]
    public async Task<IActionResult> StageAll([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        await _gitService.StageAllAsync(dto.WorkspacePath, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/unstage")]
    public async Task<IActionResult> Unstage([FromBody] GitFileActionDto dto, CancellationToken ct)
    {
        await _gitService.UnstageAsync(dto.WorkspacePath, dto.Path, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/discard")]
    public async Task<IActionResult> Discard([FromBody] GitFileActionDto dto, CancellationToken ct)
    {
        await _gitService.DiscardChangesAsync(dto.WorkspacePath, dto.Path, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/commit")]
    public async Task<IActionResult> Commit([FromBody] GitCommitDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.CommitAsync(dto.WorkspacePath, dto.Message, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/generate-commit-message")]
    [BadRequestOnError]
    public async Task<IActionResult> GenerateCommitMessage([FromBody] GenerateCommitMsgDto dto, CancellationToken ct)
    {
        var message = await _orchestrator.GenerateCommitMessageAsync(dto.WorkspacePath, dto.ProviderId, dto.ModelId, ct);
        return Ok(new { message });
    }

    [HttpPost("git/checkout")]
    public async Task<IActionResult> Checkout([FromBody] GitBranchDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.CheckoutBranchAsync(dto.WorkspacePath, dto.BranchName, dto.CreateNew, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/push")]
    public async Task<IActionResult> Push([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.PushAsync(dto.WorkspacePath, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/pull")]
    public async Task<IActionResult> Pull([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.PullAsync(dto.WorkspacePath, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/fetch")]
    public async Task<IActionResult> Fetch([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.FetchAsync(dto.WorkspacePath, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpGet("git/remote")]
    public async Task<IActionResult> GetRemote([FromQuery] string workspacePath, CancellationToken ct)
        => Ok(new { remoteUrl = await _gitService.GetRemoteUrlAsync(workspacePath, ct) });

    [HttpPost("git/remote")]
    public async Task<IActionResult> SetRemote([FromBody] GitRemoteDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.SetRemoteAsync(dto.WorkspacePath, dto.RemoteUrl, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/stash")]
    public async Task<IActionResult> Stash([FromBody] GitStashDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.StashAsync(dto.WorkspacePath, dto.Message, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/stash-pop")]
    public async Task<IActionResult> StashPop([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.StashPopAsync(dto.WorkspacePath, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/init")]
    public async Task<IActionResult> Init([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.InitRepoAsync(dto.WorkspacePath, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }
}
