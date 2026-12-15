using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.BackgroundJobs;

/// <summary>
/// Runs one background job: an ordinary agent turn whose only workspace root is the job's worktree, so every tool,
/// the terminal, diagnostics, the code index, checkpoints and hooks work there and nowhere else. The usual turn limits
/// and loop guards apply, plus the job's wall-clock limit and token budget. Whatever happens, the changes made so far
/// are committed to the job branch so the user can review them.
/// </summary>
public sealed class BackgroundJobRunner
{
    public const string TimeLimitStopReason = "time_limit";

    private readonly IAgentOrchestrator _orchestrator;
    private readonly IMultiAgentManager _jobs;
    private readonly ISettingsService _settings;
    private readonly IWorktreeService _worktrees;
    private readonly BackgroundApprovalRelay _approvals;
    private readonly BackgroundJobOptions _options;

    public BackgroundJobRunner(
        IAgentOrchestrator orchestrator,
        IMultiAgentManager jobs,
        ISettingsService settings,
        IWorktreeService worktrees,
        BackgroundApprovalRelay approvals,
        BackgroundJobOptions options)
    {
        _orchestrator = orchestrator;
        _jobs = jobs;
        _settings = settings;
        _worktrees = worktrees;
        _approvals = approvals;
        _options = options;
    }

    /// <summary>The folder the job works in: the worktree, or the root's sub-folder of it when the root is below the repository top.</summary>
    /// <summary>The recorded worktree of the job, for Git calls that must not trust the worktree's own <c>.git</c> file.</summary>
    public static JobWorktree Worktree(AgentJob job) =>
        new(job.RepositoryRoot!, job.WorktreePath!, job.WorktreeGitDir!, job.BaseCommit!);

    public static string JobRoot(AgentJob job) =>
        string.IsNullOrEmpty(job.RootPrefix)
            ? job.WorktreePath!
            : Path.Combine(job.WorktreePath!, job.RootPrefix.Replace('/', Path.DirectorySeparatorChar));

    public async Task RunAsync(BackgroundJobLaunch launch)
    {
        var job = launch.Job;
        var settings = await _settings.GetSettingsAsync();
        var limit = _options.WallClockLimitOverride ?? TimeSpan.FromMinutes(Math.Clamp(settings.BackgroundJobMaxMinutes, 1, 480));
        using var wallClock = new CancellationTokenSource(limit);
        var jobToken = _jobs.GetJobToken(job.Id, wallClock.Token);
        if (jobToken.IsCancellationRequested)
        {
            await FinishAsync(job, null, null, cancelled: true, timedOut: false);
            return;
        }

        _jobs.UpdateJob(job.Id, j =>
        {
            j.Status = AgentTaskStatus.Running;
            Log(j, "İş başladı; çalışma kopyası: " + j.WorktreePath);
        });

        var workspace = Workspace.SingleRoot(JobRoot(job));
        workspace.Name = job.RootName ?? workspace.Name;
        workspace.Roots[0].Name = job.RootName ?? workspace.Roots[0].Name;
        var tokenBudget = Math.Clamp(settings.BackgroundJobTokenBudget, 10_000, 10_000_000);
        var request = new ChatTurnRequest(
            job.SessionId!, job.TaskPrompt, job.ModeId, launch.ProviderId, string.IsNullOrEmpty(job.ModelId) ? null : job.ModelId, null,
            PermissionMode: job.PermissionMode ?? PermissionModes.Ask)
        {
            Background = new BackgroundTurnOptions(job.Id, workspace, tokenBudget)
        };

        string? stopReason = null;
        string? error = null;
        using (_approvals.Attach(job, settings, jobToken))
        {
            try
            {
                await foreach (var evt in _orchestrator.RunChatTurnAsync(request, wallClock.Token))
                {
                    if (evt.Type != "subagent") _approvals.ClearAnswered(job);
                    switch (evt.Type)
                    {
                        case "notice":
                            _jobs.UpdateJob(job.Id, j => Log(j, evt.Text ?? string.Empty));
                            break;
                        case "error":
                            error = evt.Text;
                            _jobs.UpdateJob(job.Id, j => Log(j, "Hata: " + evt.Text));
                            break;
                        case "done":
                            stopReason = evt.StopReason;
                            break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Cancelled by the user or stopped by the wall-clock limit; told apart below.
            }
            catch (Exception ex)
            {
                error = ex.Message;
                _jobs.UpdateJob(job.Id, j => Log(j, "Hata: " + ex.Message));
            }
        }

        var timedOut = wallClock.IsCancellationRequested;
        // A cancelled turn records the job as Cancelled; checked too because the turn can finish inside the Cancel()
        // call itself, before this job's own linked token has been signalled.
        var cancelled = !timedOut && (jobToken.IsCancellationRequested || job.Status == AgentTaskStatus.Cancelled);
        await FinishAsync(job, stopReason, error, cancelled, timedOut);
    }

    private async Task FinishAsync(AgentJob job, string? stopReason, string? error, bool cancelled, bool timedOut)
    {
        string? tip = null;
        IReadOnlyList<JobFileChange> changes = [];
        string? commitError = null;
        try
        {
            tip = await _worktrees.CommitAllAsync(Worktree(job), $"EsCode arka plan işi: {job.Name}", CancellationToken.None);
            changes = await _worktrees.GetChangesAsync(job.RepositoryRoot!, job.BaseCommit!, tip, CancellationToken.None);
        }
        catch (WorktreeSafetyException ex)
        {
            commitError = ex.Message;
            stopReason = ex.StopReason;
        }
        catch (Exception ex)
        {
            commitError = ex.Message;
        }

        _jobs.UpdateJob(job.Id, j =>
        {
            j.PendingApproval = null;
            j.ResultCommit = tip;
            j.ModifiedFiles = changes.Select(c => c.Path).ToList();
            j.CompletedAtUtc = DateTime.UtcNow;
            j.StopReason = commitError is not null && stopReason is WorktreeSafetyException.TamperedStopReason or WorktreeSafetyException.UnsafeAttributesStopReason
                ? stopReason
                : timedOut ? TimeLimitStopReason : stopReason;
            j.Status = cancelled
                ? AgentTaskStatus.Cancelled
                : error is not null || commitError is not null
                    ? AgentTaskStatus.Failed
                    : timedOut || stopReason is not null ? AgentTaskStatus.Paused : AgentTaskStatus.Completed;
            if (timedOut) Log(j, "Süre sınırına ulaşıldı; iş durduruldu.");
            if (commitError is not null) Log(j, "Değişiklikler commit edilemedi: " + commitError);
            if (error is not null && string.IsNullOrWhiteSpace(j.ResultSummary)) j.ResultSummary = error;
            Log(j, $"İş bitti: {changes.Count} dosya değişti.");
        });
    }

    private void Log(AgentJob job, string line)
    {
        job.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] {line}");
        if (job.Logs.Count > _options.MaxLogLines) job.Logs.RemoveRange(0, job.Logs.Count - _options.MaxLogLines);
    }
}
