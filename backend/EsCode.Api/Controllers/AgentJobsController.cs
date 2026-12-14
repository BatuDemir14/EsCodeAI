using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class AgentJobsController : ControllerBase
{
    private readonly IMultiAgentManager _multiAgentManager;
    private readonly IBackgroundJobService _backgroundJobs;

    public AgentJobsController(
        IMultiAgentManager multiAgentManager,
        IBackgroundJobService backgroundJobs)
    {
        _multiAgentManager = multiAgentManager;
        _backgroundJobs = backgroundJobs;
    }

    [HttpGet("agents/jobs")]
    public ActionResult<IReadOnlyList<AgentJob>> GetAgentJobs()
        => Ok(_multiAgentManager.GetJobs());

    [HttpGet("agents/jobs/{id}")]
    public ActionResult<AgentJob> GetAgentJob(string id)
        => _multiAgentManager.GetJob(id) is { } job ? Ok(job) : NotFound(new ApiError("İş bulunamadı."));

    [HttpPost("agents/jobs/{id}/cancel")]
    public IActionResult CancelAgentJob(string id)
        => Ok(new { cancelled = _backgroundJobs.Cancel(id) });

    /// <summary>Starts a background job in a worktree of the chosen root (issue #18).</summary>
    [HttpPost("agents/jobs")]
    public async Task<IActionResult> StartBackgroundJob([FromBody] BackgroundJobRequest request, CancellationToken ct)
        => ToResponse(await _backgroundJobs.StartAsync(request, ct));

    /// <summary>Whether the root can host a background job; <c>reason</c> says why not.</summary>
    [HttpGet("agents/jobs/root-check")]
    public async Task<ActionResult<object>> CheckRoot([FromQuery] string? workspaceId, [FromQuery] string? rootId, CancellationToken ct)
    {
        var inspection = await _backgroundJobs.CheckRootAsync(workspaceId, rootId, ct);
        return Ok(new { available = inspection.IsAvailable, reason = inspection.Reason, branch = inspection.CurrentBranch });
    }

    [HttpGet("agents/jobs/{id}/changes")]
    public async Task<ActionResult<IReadOnlyList<JobFileChange>>> GetChanges(string id, CancellationToken ct)
        => await _backgroundJobs.GetChangesAsync(id, ct) is { } changes
            ? Ok(changes)
            : NotFound(new ApiError("Bu işin incelenecek bir sonucu yok."));

    [HttpGet("agents/jobs/{id}/file")]
    public async Task<ActionResult<JobFileVersions>> GetFile(string id, [FromQuery] string path, CancellationToken ct)
        => await _backgroundJobs.GetFileAsync(id, path ?? string.Empty, ct) is { } file
            ? Ok(file)
            : NotFound(new ApiError("Dosya bu işin değişiklikleri arasında değil."));

    [HttpPost("agents/jobs/{id}/merge")]
    public async Task<IActionResult> Merge(string id, [FromBody] BackgroundJobMergeDto? body, CancellationToken ct)
        => ToResponse(await _backgroundJobs.MergeAsync(id, body?.Squash ?? false, body?.ReviewedCommit, ct));

    [HttpPost("agents/jobs/{id}/keep-branch")]
    public async Task<IActionResult> KeepAsBranch(string id, CancellationToken ct)
        => ToResponse(await _backgroundJobs.KeepAsBranchAsync(id, ct));

    [HttpPost("agents/jobs/{id}/discard")]
    public async Task<IActionResult> Discard(string id, CancellationToken ct)
        => ToResponse(await _backgroundJobs.DiscardAsync(id, ct));

    private IActionResult ToResponse(BackgroundJobActionResult result)
    {
        var body = new BackgroundJobActionResponse(result.Success, result.Message, result.Job, result.ConflictingFiles ?? []);
        return result.Status switch
        {
            BackgroundJobActionStatus.Ok => Ok(body),
            BackgroundJobActionStatus.NotFound => NotFound(new ApiError(result.Message)),
            BackgroundJobActionStatus.Refused when result.Job is null => BadRequest(new ApiError(result.Message)),
            _ => Conflict(body)
        };
    }
}
