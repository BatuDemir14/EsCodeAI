using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Background agent jobs (issue #18): each runs in a Git worktree of its own on a new branch, outside the user's
/// folder, at most <c>MaxParallelSubAgents</c> at a time (the rest wait in a queue). The user reviews the result as a
/// diff against the base commit, then applies it to the current branch, keeps it as a branch or discards it.
/// </summary>
public interface IBackgroundJobService
{
    /// <summary>Whether a root can host a background job, and why not.</summary>
    Task<WorktreeInspection> CheckRootAsync(string? workspaceId, string? rootId, CancellationToken ct = default);

    /// <summary>Creates the worktree from the root's current HEAD and queues the job.</summary>
    Task<BackgroundJobActionResult> StartAsync(BackgroundJobRequest request, CancellationToken ct = default);

    /// <summary>Stops a queued or running job; its changes so far are committed to its branch for review.</summary>
    bool Cancel(string jobId);

    /// <summary>Files the job changed, relative to the repository top; null for an unknown job or one without a result yet.</summary>
    Task<IReadOnlyList<JobFileChange>?> GetChangesAsync(string jobId, CancellationToken ct = default);

    /// <summary>One changed file at the base commit and at the job's result; null when the job or the file is unknown.</summary>
    Task<JobFileVersions?> GetFileAsync(string jobId, string path, CancellationToken ct = default);

    /// <summary>
    /// Merges the job's reviewed commit into the user's current branch (explicit user action only); then removes the
    /// worktree and branch. <paramref name="reviewedCommit"/> is the result the user looked at: when the job's result
    /// differs, nothing is merged. A job that is still running is stopped and nothing is merged.
    /// </summary>
    Task<BackgroundJobActionResult> MergeAsync(string jobId, bool squash, string? reviewedCommit = null, CancellationToken ct = default);

    /// <summary>Removes the worktree and keeps the branch for the user.</summary>
    Task<BackgroundJobActionResult> KeepAsBranchAsync(string jobId, CancellationToken ct = default);

    /// <summary>Stops the job if needed, kills its processes and removes its worktree and branch.</summary>
    Task<BackgroundJobActionResult> DiscardAsync(string jobId, CancellationToken ct = default);

    /// <summary>Completes when the job is neither queued nor running.</summary>
    Task WaitForJobAsync(string jobId, CancellationToken ct = default);

    /// <summary>At start-up: commits what interrupted jobs left, finishes interrupted clean-ups and removes orphaned worktrees.</summary>
    Task RecoverAsync(CancellationToken ct = default);
}
