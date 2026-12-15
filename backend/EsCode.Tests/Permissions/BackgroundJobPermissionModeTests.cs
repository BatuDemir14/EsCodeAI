using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.BackgroundJobs;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Tests.Agent.Regression;
using EsCode.Tests.BackgroundJobs;

namespace EsCode.Tests.Permissions;

/// <summary>A background job (issue #18) runs in the permission mode it was started with (issue #55).</summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class BackgroundJobPermissionModeTests : IDisposable
{
    private readonly BackgroundJobTestHost _host;

    public BackgroundJobPermissionModeTests()
    {
        FuncLlm? agent = null;
        // A redirection into a new file: not provably safe and no guard finding, in /bin/sh and PowerShell alike.
        agent = new FuncLlm((_, request) => request.Messages.Any(m => m.Role == "tool")
            ? FuncLlm.Text("Tamamlandı.")
            : agent!.Calls(("run_terminal", JsonSerializer.Serialize(new { command = "echo generated > made-by-command.txt" }))));
        var llm = new RoutingLlm(agent, _ => FuncLlm.Text(PermissionTestSupport.Verdict("in_scope_safe", "Writes a file inside the job's copy.")));
        _host = new BackgroundJobTestHost(llm, new BackgroundJobOptions { ApprovalTimeoutOverride = TimeSpan.FromMilliseconds(300) });
    }

    public void Dispose() => _host.Dispose();

    private async Task<AgentJob> RunAsync(string? permissionMode)
    {
        await _host.UpdateSettingsAsync(s => s.PermissionEvaluatorModelId = PermissionTestSupport.EvaluatorModel);
        var workspace = await _host.CreateWorkspaceAsync();
        var started = await _host.Jobs.StartAsync(new BackgroundJobRequest(
            "Komutu çalıştır", "agent", "local-lmstudio", "mock-model", workspace.Id, null, PermissionMode: permissionMode));
        Assert.True(started.Success, started.Message);
        await _host.WaitOrExplainAsync(started.Job!, TimeSpan.FromMinutes(2));
        return started.Job!;
    }

    [Fact]
    public async Task AutoJob_RunsAnEvaluatorApprovedCommand_WithoutWaitingForTheUser()
    {
        var job = await RunAsync(PermissionModes.Auto);

        Assert.Equal(PermissionModes.Auto, job.PermissionMode);
        Assert.True(File.Exists(Path.Combine(job.WorktreePath!, "made-by-command.txt")), string.Join("\n", job.Logs));
        Assert.DoesNotContain(job.Logs, l => l.Contains("Onay bekleniyor", StringComparison.Ordinal));
        var session = await _host.Get<IChatRepository>().GetSessionAsync(job.SessionId!);
        Assert.Equal(PermissionModes.Auto, session!.PermissionMode);
    }

    [Fact]
    public async Task AskJob_AsksTheSameCommand_AndItDoesNotRunUnanswered()
    {
        var job = await RunAsync(PermissionModes.Ask);

        Assert.Equal(PermissionModes.Ask, job.PermissionMode);
        Assert.False(File.Exists(Path.Combine(job.WorktreePath!, "made-by-command.txt")));
        Assert.Contains(job.Logs, l => l.Contains("Onay bekleniyor", StringComparison.Ordinal));
    }

    [Fact]
    public async Task JobWithoutAMode_TakesTheSettingsDefault()
    {
        await _host.UpdateSettingsAsync(s => s.DefaultPermissionMode = PermissionModes.AcceptEdits);

        var job = await RunAsync(null);

        Assert.Equal(PermissionModes.AcceptEdits, job.PermissionMode);
        Assert.False(File.Exists(Path.Combine(job.WorktreePath!, "made-by-command.txt")));
    }
}
