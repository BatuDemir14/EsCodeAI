using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.BackgroundJobs;

/// <inheritdoc cref="IBackgroundJobService"/>
public sealed class BackgroundJobService : IBackgroundJobService, IDisposable
{
    private readonly IMultiAgentManager _jobs;
    private readonly IWorkspaceRepository _workspaces;
    private readonly IWorktreeService _worktrees;
    private readonly IModePolicyService _modes;
    private readonly ISettingsService _settings;
    private readonly ISessionTurnTracker _turns;
    private readonly BackgroundJobScheduler _scheduler;
    private readonly BackgroundJobCleaner _cleaner;
    private readonly SemaphoreSlim _actionLock = new(1, 1);

    public BackgroundJobService(
        IMultiAgentManager jobs,
        IWorkspaceRepository workspaces,
        IWorktreeService worktrees,
        IModePolicyService modes,
        ISettingsService settings,
        ISessionTurnTracker turns,
        BackgroundJobScheduler scheduler,
        BackgroundJobCleaner cleaner)
    {
        _jobs = jobs;
        _workspaces = workspaces;
        _worktrees = worktrees;
        _modes = modes;
        _settings = settings;
        _turns = turns;
        _scheduler = scheduler;
        _cleaner = cleaner;
    }

    public async Task<WorktreeInspection> CheckRootAsync(string? workspaceId, string? rootId, CancellationToken ct = default)
    {
        var (root, error) = await ResolveRootAsync(workspaceId, rootId, ct);
        return root is null ? WorktreeInspection.Unavailable(error!) : await _worktrees.InspectAsync(root.Path, ct);
    }

    public async Task<BackgroundJobActionResult> StartAsync(BackgroundJobRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt)) return BackgroundJobActionResult.Refused("Görev metni boş olamaz.");
        if (!string.Equals(request.Isolation ?? "worktree", "worktree", StringComparison.OrdinalIgnoreCase))
        {
            return BackgroundJobActionResult.Refused("Arka plan işleri yalnızca izole çalışma kopyasında (worktree) çalışır.");
        }

        var (root, error) = await ResolveRootAsync(request.WorkspaceId, request.RootId, ct);
        if (root is null) return BackgroundJobActionResult.Refused(error!);
        var repository = await _worktrees.InspectAsync(root.Path, ct);
        if (!repository.IsAvailable) return BackgroundJobActionResult.Refused(repository.Reason!);

        var mode = await _modes.GetModeAsync(string.IsNullOrWhiteSpace(request.ModeId) ? "agent" : request.ModeId, ct);
        // Issue #55: the job runs in the permission mode it was started with (the composer's), else the settings default.
        var permissionMode = PermissionModes.Parse(request.PermissionMode)
            ?? PermissionModes.Normalize((await _settings.GetSettingsAsync(ct)).DefaultPermissionMode);
        var title = AgentText.BuildTitle(request.Prompt);
        var job = new AgentJob
        {
            Name = title,
            Role = "Arka plan işi",
            TaskPrompt = request.Prompt,
            ModeId = mode.Id,
            PermissionMode = permissionMode,
            ModelId = request.Model?.Trim() ?? string.Empty,
            Status = AgentTaskStatus.Queued,
            Isolation = JobIsolationMode.Worktree,
            WorkspaceId = request.WorkspaceId,
            RootId = root.Id,
            RootName = root.Name,
            RootPath = root.Path,
            RepositoryRoot = repository.RepositoryRoot,
            RootPrefix = repository.Prefix
        };
        job.SessionId = "bg-" + job.Id;

        var created = await _worktrees.CreateAsync(repository, job.Id, title, ct);
        job.WorktreePath = created.WorktreePath;
        job.WorktreeGitDir = created.GitDir;
        job.BranchName = created.BranchName;
        job.BaseCommit = created.BaseCommit;
        job.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Çalışma kopyası {created.BaseCommit[..Math.Min(12, created.BaseCommit.Length)]} commit'inden '{created.BranchName}' dalında oluşturuldu; sırada.");

        _jobs.RegisterJob(job);
        await _scheduler.EnqueueAsync(new BackgroundJobLaunch(job, request.ProviderId));
        return BackgroundJobActionResult.Ok(job, "Arka plan işi başlatıldı.");
    }

    public bool Cancel(string jobId)
    {
        var job = _jobs.GetJob(jobId);
        if (job is null || job.Isolation != JobIsolationMode.Worktree) return _jobs.CancelJob(jobId);
        var cancelled = _jobs.CancelJob(jobId);
        if (_scheduler.RemoveQueued(jobId))
        {
            _jobs.UpdateJob(jobId, j =>
            {
                j.ResultCommit = j.BaseCommit;
                j.ModifiedFiles = [];
            });
        }
        return cancelled;
    }

    public async Task<IReadOnlyList<JobFileChange>?> GetChangesAsync(string jobId, CancellationToken ct = default)
    {
        var job = _jobs.GetJob(jobId);
        if (job is not { Isolation: JobIsolationMode.Worktree, ResultCommit: not null, BaseCommit: not null, RepositoryRoot: not null }) return null;
        if (job.ReviewState is JobReviewState.Merged or JobReviewState.Discarded) return null;
        return await _worktrees.GetChangesAsync(job.RepositoryRoot, job.BaseCommit, job.ResultCommit, ct);
    }

    public async Task<JobFileVersions?> GetFileAsync(string jobId, string path, CancellationToken ct = default)
    {
        var changes = await GetChangesAsync(jobId, ct);
        if (changes is null || !changes.Any(c => c.Path == path)) return null;
        var job = _jobs.GetJob(jobId)!;
        return await _worktrees.GetFileVersionsAsync(job.RepositoryRoot!, job.BaseCommit!, job.ResultCommit!, path, ct);
    }

    public async Task<BackgroundJobActionResult> MergeAsync(string jobId, bool squash, string? reviewedCommit = null, CancellationToken ct = default)
    {
        var running = _jobs.GetJob(jobId);
        if (running is { Isolation: JobIsolationMode.Worktree } && _scheduler.IsActive(jobId))
        {
            // Never merge what is still changing: stop the job; its final result needs a review of its own.
            Cancel(jobId);
            await _scheduler.WhenFinished(jobId).WaitAsync(ct);
            return BackgroundJobActionResult.Invalid("İş hâlâ çalışıyordu; durduruldu. Son hâlini inceleyip yeniden uygulayın.", running);
        }

        await _actionLock.WaitAsync(ct);
        try
        {
            var job = _jobs.GetJob(jobId);
            if (job is null || job.Isolation != JobIsolationMode.Worktree) return BackgroundJobActionResult.NotFound();
            if (ReviewBlocker(job) is { } blocker) return BackgroundJobActionResult.Invalid(blocker, job);
            if (job.StopReason is WorktreeSafetyException.TamperedStopReason or WorktreeSafetyException.UnsafeAttributesStopReason)
            {
                return BackgroundJobActionResult.Refused("Bu işin çalışma kopyası güvenlik denetiminden geçmedi; değişiklikleri uygulanamaz, yalnızca atılabilir.", job);
            }
            if (reviewedCommit is not null && !string.Equals(reviewedCommit, job.ResultCommit, StringComparison.OrdinalIgnoreCase))
            {
                return BackgroundJobActionResult.Invalid("İncelediğiniz sonuç işin son sonucu değil; değişiklikleri yeniden inceleyin.", job);
            }
            // Nothing of the job may run while its result is applied (language servers, MCP servers of the worktree).
            await _cleaner.StopProcessesAsync(job, ct);
            var changes = await _worktrees.GetChangesAsync(job.RepositoryRoot!, job.BaseCommit!, job.ResultCommit!, ct);
            if (changes.Count == 0) return BackgroundJobActionResult.Invalid("Bu işte uygulanacak değişiklik yok.", job);

            // A chat turn writing in the user's folder at the same time would race with the merge.
            using var exclusive = _turns.TryBeginRestore("bgjob-merge-" + job.Id, [job.RootPath!]);
            if (exclusive is null)
            {
                return BackgroundJobActionResult.Refused("Bu klasörde şu an bir ajan turu ya da geri yükleme sürüyor; bittiğinde tekrar deneyin.", job);
            }

            var result = await _worktrees.MergeAsync(job.RootPath!, job.BranchName!, job.ResultCommit!, squash, $"EsCode arka plan işi: {job.Name}", ct);
            if (!result.Success)
            {
                _jobs.UpdateJob(job.Id, j => j.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Uygulanamadı: {result.Message}"));
                return result.ConflictingFiles.Count > 0
                    ? new BackgroundJobActionResult(BackgroundJobActionStatus.MergeConflict, result.Message, job, result.ConflictingFiles)
                    : BackgroundJobActionResult.Refused(result.Message, job);
            }

            _jobs.UpdateJob(job.Id, j =>
            {
                j.ReviewState = JobReviewState.Merged;
                j.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] {result.Message}");
            });
            return await FinishCleanupAsync(job, deleteBranch: true, result.Message, ct);
        }
        finally
        {
            _actionLock.Release();
        }
    }

    public async Task<BackgroundJobActionResult> KeepAsBranchAsync(string jobId, CancellationToken ct = default)
    {
        await _actionLock.WaitAsync(ct);
        try
        {
            var job = _jobs.GetJob(jobId);
            if (job is null || job.Isolation != JobIsolationMode.Worktree) return BackgroundJobActionResult.NotFound();
            if (ReviewBlocker(job) is { } blocker) return BackgroundJobActionResult.Invalid(blocker, job);
            _jobs.UpdateJob(job.Id, j => j.ReviewState = JobReviewState.KeptAsBranch);
            return await FinishCleanupAsync(job, deleteBranch: false, $"Değişiklikler '{job.BranchName}' dalında bırakıldı.", ct);
        }
        finally
        {
            _actionLock.Release();
        }
    }

    public async Task<BackgroundJobActionResult> DiscardAsync(string jobId, CancellationToken ct = default)
    {
        var job = _jobs.GetJob(jobId);
        if (job is null || job.Isolation != JobIsolationMode.Worktree) return BackgroundJobActionResult.NotFound();
        if (job.ReviewState is JobReviewState.Merged or JobReviewState.KeptAsBranch && job.CleanedUp)
        {
            return BackgroundJobActionResult.Invalid("Bu iş için karar zaten verildi.", job);
        }

        // Stop it first: its terminal commands and hooks die with the cancelled turn.
        Cancel(jobId);
        await _scheduler.WhenFinished(jobId).WaitAsync(ct);

        await _actionLock.WaitAsync(ct);
        try
        {
            if (job.ReviewState == JobReviewState.Open) _jobs.UpdateJob(job.Id, j => j.ReviewState = JobReviewState.Discarded);
            return await FinishCleanupAsync(job, deleteBranch: job.ReviewState != JobReviewState.KeptAsBranch, "İş atıldı; çalışma kopyası ve dalı silindi.", ct);
        }
        finally
        {
            _actionLock.Release();
        }
    }

    public void Dispose() => _actionLock.Dispose();

    public Task WaitForJobAsync(string jobId, CancellationToken ct = default) => _scheduler.WhenFinished(jobId).WaitAsync(ct);

    public async Task RecoverAsync(CancellationToken ct = default)
    {
        var worktreeJobs = _jobs.GetJobs().Where(j => j.Isolation == JobIsolationMode.Worktree && !j.CleanedUp).ToList();
        foreach (var job in worktreeJobs)
        {
            if (job.ReviewState != JobReviewState.Open)
            {
                await FinishCleanupAsync(job, job.ReviewState != JobReviewState.KeptAsBranch, string.Empty, ct);
            }
            else if (job.Status == AgentTaskStatus.Interrupted && job.WorktreePath is not null && Directory.Exists(job.WorktreePath))
            {
                await CommitLeftoversAsync(job, ct);
            }
        }

        var all = _jobs.GetJobs().Where(j => j.Isolation == JobIsolationMode.Worktree).ToList();
        var owned = all.Where(j => !j.CleanedUp && j.WorktreePath is not null).Select(j => j.WorktreePath!).ToList();
        var repositories = all.Where(j => j.RepositoryRoot is not null).Select(j => j.RepositoryRoot!).Distinct().ToList();
        await _worktrees.RemoveOrphansAsync(owned, repositories, ct);
    }

    private async Task CommitLeftoversAsync(AgentJob job, CancellationToken ct)
    {
        try
        {
            var tip = await _worktrees.CommitAllAsync(BackgroundJobRunner.Worktree(job), $"EsCode arka plan işi (yarıda kaldı): {job.Name}", ct);
            var changes = await _worktrees.GetChangesAsync(job.RepositoryRoot!, job.BaseCommit!, tip, ct);
            _jobs.UpdateJob(job.Id, j =>
            {
                j.ResultCommit = tip;
                j.ModifiedFiles = changes.Select(c => c.Path).ToList();
            });
        }
        catch (Exception ex)
        {
            _jobs.UpdateJob(job.Id, j =>
            {
                if (ex is WorktreeSafetyException safety) j.StopReason = safety.StopReason;
                j.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Yarıda kalan değişiklikler commit edilemedi: {ex.Message}");
            });
        }
    }

    private async Task<BackgroundJobActionResult> FinishCleanupAsync(AgentJob job, bool deleteBranch, string message, CancellationToken ct)
    {
        var error = await _cleaner.CleanAsync(job, deleteBranch, ct);
        _jobs.UpdateJob(job.Id, j =>
        {
            j.CleanedUp = error is null;
            j.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] {error ?? "Çalışma kopyası temizlendi."}");
        });
        return error is null
            ? BackgroundJobActionResult.Ok(job, message)
            : BackgroundJobActionResult.Refused(message.Length > 0 ? $"{message} Ancak: {error}" : error, job);
    }

    /// <summary>Why the job's result cannot be applied or kept yet; null when it can.</summary>
    private string? ReviewBlocker(AgentJob job)
    {
        if (_scheduler.IsActive(job.Id) || job.Status is AgentTaskStatus.Running or AgentTaskStatus.Queued or AgentTaskStatus.WaitingForApproval)
        {
            return "İş hâlâ çalışıyor; önce bitmesini bekleyin veya durdurun.";
        }
        if (job.ReviewState != JobReviewState.Open || job.CleanedUp) return "Bu iş için karar zaten verildi.";
        if (job.ResultCommit is null || job.BaseCommit is null || job.BranchName is null || job.RootPath is null)
        {
            return "İşin sonucu henüz commit edilmedi.";
        }
        return null;
    }

    private async Task<(WorkspaceRoot? Root, string? Error)> ResolveRootAsync(string? workspaceId, string? rootId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workspaceId)) return (null, "Bir çalışma alanı seçin.");
        var workspace = await _workspaces.GetAsync(workspaceId, ct);
        if (workspace is null) return (null, "Çalışma alanı bulunamadı.");
        if (!string.IsNullOrWhiteSpace(rootId))
        {
            var root = workspace.FindRootById(rootId);
            return root is null ? (null, "Kök klasör bulunamadı.") : (root, null);
        }
        return workspace.Roots.Count switch
        {
            1 => (workspace.Roots[0], null),
            0 => (null, "Çalışma alanında klasör yok."),
            _ => (null, "Bu çalışma alanında birden çok kök var; işin çalışacağı kökü seçin.")
        };
    }
}
