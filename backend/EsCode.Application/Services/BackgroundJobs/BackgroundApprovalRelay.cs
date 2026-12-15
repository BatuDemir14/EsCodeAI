using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.BackgroundJobs;

/// <summary>
/// Lets a background job ask the user through the normal approval flow. A background job has no chat stream, so its
/// session's listener records the question on the job (shown on the job card, the job named in the text) and answers
/// arrive through the usual approval endpoint. An unanswered question is rejected after the configured time: a job
/// never waits forever and nothing is ever approved automatically.
/// </summary>
public sealed class BackgroundApprovalRelay
{
    private readonly ITerminalApprovalService _approvals;
    private readonly IMultiAgentManager _jobs;
    private readonly BackgroundJobOptions _options;

    public BackgroundApprovalRelay(ITerminalApprovalService approvals, IMultiAgentManager jobs, BackgroundJobOptions options)
    {
        _approvals = approvals;
        _jobs = jobs;
        _options = options;
    }

    /// <summary>Listens for the job's questions until the result is disposed (or <paramref name="ct"/> is cancelled).</summary>
    public IDisposable Attach(AgentJob job, AppSettings settings, CancellationToken ct)
    {
        var timeout = _options.ApprovalTimeoutOverride
                      ?? TimeSpan.FromSeconds(Math.Clamp(settings.BackgroundJobApprovalTimeoutSeconds, 10, 3600));
        return _approvals.RegisterSessionListener(job.SessionId!, request => OnRequested(job, request, timeout, ct));
    }

    /// <summary>The job moved on (any later event): the question was answered.</summary>
    public void ClearAnswered(AgentJob job)
    {
        if (job.PendingApproval is null) return;
        _jobs.UpdateJob(job.Id, j =>
        {
            j.PendingApproval = null;
            if (j.Status == AgentTaskStatus.WaitingForApproval) j.Status = AgentTaskStatus.Running;
        });
    }

    private void OnRequested(AgentJob job, PendingTerminalApprovalDto request, TimeSpan timeout, CancellationToken ct)
    {
        var approval = new AgentJobApproval
        {
            ApprovalId = request.ApprovalId,
            Kind = request.Kind,
            Command = request.Command,
            WorkingDirectory = request.WorkingDirectory,
            Reason = $"Arka plan işi «{job.Name}»: {request.Reason}{GuardSummary(request)}",
            ExpiresAtUtc = DateTime.UtcNow + timeout
        };
        _jobs.UpdateJob(job.Id, j =>
        {
            j.PendingApproval = approval;
            j.Status = AgentTaskStatus.WaitingForApproval;
            j.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Onay bekleniyor ({request.Kind}): {Short(request.Command)}");
        });
        _ = RejectWhenExpiredAsync(job, approval.ApprovalId, timeout, ct);
    }

    /// <summary>For a guarded approval (issue #52): the rules that fired and the warning, so the job card says why.</summary>
    private static string GuardSummary(PendingTerminalApprovalDto request) =>
        request.Guard is { } guard
            ? $" — Kural: {string.Join("; ", guard.Rules.Select(r => r.Text))}{(guard.Warning is null ? string.Empty : " — " + guard.Warning)}"
            : string.Empty;

    private async Task RejectWhenExpiredAsync(AgentJob job, string approvalId, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            await Task.Delay(timeout, ct);
        }
        catch (OperationCanceledException)
        {
            // The job ended; its pending request was cancelled with it.
            return;
        }

        // Clear the job's question before the waiting call resumes (resolving lets it continue at once), so nobody
        // sees a rejected question still pending; the user's own answer clears it through the listener instead.
        _jobs.UpdateJob(job.Id, j =>
        {
            if (j.PendingApproval?.ApprovalId != approvalId) return;
            j.PendingApproval = null;
            if (j.Status == AgentTaskStatus.WaitingForApproval) j.Status = AgentTaskStatus.Running;
            j.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Onay {timeout.TotalSeconds:0} saniye içinde yanıtlanmadı; reddedildi.");
        });
        _approvals.ResolveApproval(approvalId, TerminalApprovalDecision.Reject);
    }

    private static string Short(string text) => text.Length <= 120 ? text : text[..120] + " …";
}
