using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.BackgroundJobs;

/// <summary>
/// Removes what a background job left behind, in an order that never deletes files a process still uses: the job's
/// processes first (terminal commands and hooks end with its cancelled turn; language servers and MCP servers of the
/// worktree are stopped here), then its code index, checkpoints, pending diff records, hook approval and chat
/// session, then the worktree, and the branch only when the user merged or discarded the job.
/// </summary>
public sealed class BackgroundJobCleaner
{
    private readonly IWorktreeService _worktrees;
    private readonly ILanguageServerManager _languageServers;
    private readonly IMcpClientManager _mcp;
    private readonly ICodeIndexService _codeIndex;
    private readonly ICheckpointService _checkpoints;
    private readonly IPendingDiffCanceller _pendingDiffs;
    private readonly IHookCatalogService _hooks;
    private readonly IChatRepository _chat;
    private readonly ISessionTurnTracker _turns;

    public BackgroundJobCleaner(
        IWorktreeService worktrees,
        ILanguageServerManager languageServers,
        IMcpClientManager mcp,
        ICodeIndexService codeIndex,
        ICheckpointService checkpoints,
        IPendingDiffCanceller pendingDiffs,
        IHookCatalogService hooks,
        IChatRepository chat,
        ISessionTurnTracker turns)
    {
        _worktrees = worktrees;
        _languageServers = languageServers;
        _mcp = mcp;
        _codeIndex = codeIndex;
        _checkpoints = checkpoints;
        _pendingDiffs = pendingDiffs;
        _hooks = hooks;
        _chat = chat;
        _turns = turns;
    }

    /// <summary>Stops the language servers and MCP servers that run for the job's worktree.</summary>
    public async Task StopProcessesAsync(AgentJob job, CancellationToken ct = default)
    {
        if (job.WorktreePath is null) return;
        foreach (var root in new[] { BackgroundJobRunner.JobRoot(job), job.WorktreePath }.Distinct())
        {
            await _languageServers.StopAsync(root, null, ct);
            await _mcp.StopWorkspaceServersAsync(root);
        }
    }

    /// <summary>Null when everything was removed; otherwise what could not be (the job stays not cleaned up).</summary>
    public async Task<string?> CleanAsync(AgentJob job, bool deleteBranch, CancellationToken ct = default)
    {
        if (job.WorktreePath is null || job.RepositoryRoot is null) return null;
        var jobRoot = BackgroundJobRunner.JobRoot(job);
        var roots = new[] { jobRoot, job.WorktreePath }.Distinct().ToArray();

        // Nothing may run in the worktree while it is removed; a turn there holds it until it ends.
        using var exclusive = _turns.TryBeginRestore("bgjob-clean-" + job.Id, roots);
        if (exclusive is null) return "İş hâlâ çalışma kopyasında çalışıyor; durmasını bekleyin.";

        await StopProcessesAsync(job, ct);
        foreach (var root in roots)
        {
            await _codeIndex.DeleteAsync(root, ct);
            await _pendingDiffs.CancelPendingSinceAsync([root], DateTime.MinValue, ct);
            _hooks.Revoke(root);
        }
        if (job.SessionId is not null)
        {
            await _checkpoints.DeleteForSessionAsync(job.SessionId, ct);
            await _chat.DeleteSessionAsync(job.SessionId, ct);
        }

        var error = await _worktrees.RemoveWorktreeAsync(job.RepositoryRoot, job.WorktreePath, ct);
        if (error is not null) return "Çalışma kopyası kaldırılamadı: " + error;
        if (deleteBranch && job.BranchName is not null)
        {
            var branchError = await _worktrees.DeleteBranchAsync(job.RepositoryRoot, job.BranchName, ct);
            if (branchError is not null) return "Dal silinemedi: " + branchError;
        }
        return null;
    }
}
