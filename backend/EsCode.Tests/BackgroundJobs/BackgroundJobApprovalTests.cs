using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.BackgroundJobs;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Tests.Agent.Regression;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>A background job asks through the normal approval flow, names itself, and is rejected when nobody answers.</summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class BackgroundJobApprovalTests : IDisposable
{
    private readonly BackgroundJobTestHost _host;

    public BackgroundJobApprovalTests()
    {
        FuncLlm? llm = null;
        llm = new FuncLlm((_, request) => request.Messages.Any(m => m.Role == "tool")
            ? FuncLlm.Text("Tamamlandı.")
            : llm!.Calls(("run_terminal", JsonSerializer.Serialize(new { command = "touch yapildi.txt" }))));
        _host = new BackgroundJobTestHost(llm, new BackgroundJobOptions { ApprovalTimeoutOverride = TimeSpan.FromMilliseconds(300) });
    }

    public void Dispose() => _host.Dispose();

    private AgentJob RegisterJob()
    {
        var job = new AgentJob { Name = "Testleri düzelt", Isolation = JobIsolationMode.Worktree, Status = AgentTaskStatus.Running };
        job.SessionId = "bg-" + job.Id;
        return _host.Get<IMultiAgentManager>().RegisterJob(job);
    }

    [Fact]
    public async Task AQuestion_IsShownOnTheJob_WithItsName_AndRejectedWhenUnanswered()
    {
        var job = RegisterJob();
        var settings = await _host.Get<ISettingsService>().GetSettingsAsync();
        using var attached = _host.Get<BackgroundApprovalRelay>().Attach(job, settings, CancellationToken.None);

        var decision = _host.Get<ITerminalApprovalService>().RequestApprovalAsync(job.SessionId, "/tmp/w", "npm install", "Komut onay bekliyor.");

        Assert.NotNull(job.PendingApproval);
        Assert.Contains("«Testleri düzelt»", job.PendingApproval!.Reason);
        Assert.Equal(("npm install", AgentTaskStatus.WaitingForApproval), (job.PendingApproval.Command, job.Status));
        Assert.Equal(TerminalApprovalDecision.Reject, await decision.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Null(job.PendingApproval);
        Assert.Equal(AgentTaskStatus.Running, job.Status);
        Assert.Contains(job.Logs, l => l.Contains("reddedildi", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnAnswerFromTheUser_IsUsed_AndTheTimeoutDoesNotOverrideIt()
    {
        var job = RegisterJob();
        var settings = await _host.Get<ISettingsService>().GetSettingsAsync();
        using var attached = _host.Get<BackgroundApprovalRelay>().Attach(job, settings, CancellationToken.None);
        var approvals = _host.Get<ITerminalApprovalService>();

        var decision = approvals.RequestApprovalAsync(job.SessionId, "/tmp/w", "npm test", "Komut onay bekliyor.");
        Assert.True(approvals.ResolveApproval(job.PendingApproval!.ApprovalId, TerminalApprovalDecision.ApproveOnce));

        Assert.Equal(TerminalApprovalDecision.ApproveOnce, await decision);
    }

    [Fact]
    public async Task AJobWhoseCommandIsNotApproved_IsRejected_AndTheCommandNeverRuns()
    {
        await _host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "ask");
        var workspace = await _host.CreateWorkspaceAsync();

        var job = await _host.RunToEndAsync("Bir dosya oluştur", workspace);

        Assert.Equal(AgentTaskStatus.Completed, job.Status);
        Assert.False(File.Exists(Path.Combine(job.WorktreePath!, "yapildi.txt")));
        Assert.Contains(job.Logs, l => l.Contains("Onay bekleniyor", StringComparison.Ordinal));
        Assert.Contains(job.Logs, l => l.Contains("reddedildi", StringComparison.Ordinal));
        Assert.Null(job.PendingApproval);
    }
}
