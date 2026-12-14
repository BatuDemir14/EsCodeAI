using System.Text.Json;
using System.Text.Json.Nodes;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.BackgroundJobs;
using EsCode.Application.Services.Hooks;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Tests.Agent.Regression;
using EsCode.Tests.Hooks;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>Everything a job runs points at its worktree; project hooks and MCP servers do not run there by default.</summary>
public sealed class BackgroundJobIsolationTests : IDisposable
{
    private readonly List<LlmCompletionRequest> _requests = [];
    private readonly BackgroundJobTestHost _host;
    // Writes a marker into the terminal's working directory (PowerShell on Windows, /bin/sh elsewhere).
    private string _command = OperatingSystem.IsWindows() ? "Set-Content -Path cwd-marker.txt -Value ok" : "echo ok > cwd-marker.txt";

    public BackgroundJobIsolationTests()
    {
        FuncLlm? llm = null;
        llm = new FuncLlm((_, request) =>
        {
            lock (_requests) _requests.Add(request);
            return request.Messages.Any(m => m.Role == "tool")
                ? FuncLlm.Text("Tamamlandı.")
                : llm!.Calls(
                    ("run_terminal", JsonSerializer.Serialize(new { command = _command })),
                    ("write_file", JsonSerializer.Serialize(new { path = "yeni.txt", content = "x" })));
        });
        // A command that needed an answer would otherwise wait for the 300 s default before it is rejected.
        _host = new BackgroundJobTestHost(llm, new BackgroundJobOptions { ApprovalTimeoutOverride = TimeSpan.FromSeconds(5) });
    }

    private Task AllowCommandsAsync() => _host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_all");

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task TheTerminalRunsInTheWorktree()
    {
        await AllowCommandsAsync();
        using var user = _host.ApproveEverything(); // a redirection is not provably safe: asked even under auto_all
        var workspace = await _host.CreateWorkspaceAsync();

        var job = await _host.RunToEndAsync("Komutu çalıştır", workspace);

        // Checked by where the command's file appeared, not by parsing a printed path (8.3 names, casing, links).
        Assert.True(File.Exists(Path.Combine(job.WorktreePath!, "cwd-marker.txt")), string.Join("\n", job.Logs));
        Assert.False(File.Exists(Path.Combine(_host.Repo, "cwd-marker.txt")));
        Assert.False(File.Exists(Path.Combine(_host.Repo, "yeni.txt")));
        Assert.Contains("cwd-marker.txt", job.ModifiedFiles);
    }

    [Fact]
    public async Task ProjectHooksAndMcpServers_ApprovedForTheUsersFolder_DoNotRunInTheJob()
    {
        await AllowCommandsAsync();
        var scripts = Path.Combine(_host.BaseDir, "scripts");
        var recorder = HookTestSupport.WriteScript(scripts, "rec.js", HookTestSupport.RecorderScript);
        var hookOut = Path.Combine(_host.BaseDir, "hook-runs.jsonl");
        var mcpMarker = Path.Combine(_host.BaseDir, "mcp-started.txt");
        var mcpScript = HookTestSupport.WriteScript(scripts, "mcp.js", "require('fs').appendFileSync(process.argv[2], process.cwd() + '\\n');");
        _host.Write(".escode/hooks.json", HookTestSupport.HooksFile((HookEvents.PreToolUse, HookTestSupport.NodeHook(recorder, [hookOut, "0"]))));
        _host.Write(".mcp.json", new JsonObject
        {
            ["mcpServers"] = new JsonObject { ["proje"] = new JsonObject { ["command"] = "node", ["args"] = new JsonArray(mcpScript, mcpMarker) } }
        }.ToJsonString());
        BackgroundJobTestHost.Git(_host.Repo, "add", "-A");
        BackgroundJobTestHost.Git(_host.Repo, "commit", "-q", "-m", "proje hook ve MCP");
        var catalog = _host.Get<IHookCatalogService>();
        Assert.True(catalog.Approve(_host.Repo, catalog.Load([_host.Repo]).Files.Single().Fingerprint));
        var workspace = await _host.CreateWorkspaceAsync();

        var job = await _host.RunToEndAsync("Komutu çalıştır", workspace);
        var jobWorkspace = Workspace.SingleRoot(BackgroundJobRunner.JobRoot(job));
        await _host.Get<IMcpClientManager>().SyncAsync(jobWorkspace);

        Assert.Equal(AgentTaskStatus.Completed, job.Status);
        Assert.True(File.Exists(Path.Combine(job.WorktreePath!, ".escode", "hooks.json")));
        Assert.Empty(HookTestSupport.ReadRuns(hookOut));
        Assert.False(catalog.Load([BackgroundJobRunner.JobRoot(job)]).Files.Single().Approved);
        Assert.False(File.Exists(mcpMarker));
        var status = Assert.Single(await _host.Get<IMcpClientManager>().GetStatusAsync(jobWorkspace), s => s.WorkspaceRoot is not null);
        Assert.Equal(McpServerState.AwaitingApproval, status.State);
        Assert.Empty(_host.Get<IMcpClientManager>().GetToolHandlers(jobWorkspace));
    }

    [Fact]
    public async Task Discard_KillsTheJobsTerminalProcess_BeforeRemovingItsFiles()
    {
        if (OperatingSystem.IsWindows()) return; // the command below is POSIX shell
        await _host.UpdateSettingsAsync(s =>
        {
            s.TerminalApprovalPolicy = "auto_all";
            s.AgentTimeoutSeconds = 180;
        });
        _command = "echo $$ > pid.txt; exec sleep 120";
        using var user = _host.ApproveEverything();
        var workspace = await _host.CreateWorkspaceAsync();
        var job = await _host.StartAsync("Uzun komut", workspace);
        var pidFile = Path.Combine(job.WorktreePath!, "pid.txt");
        Assert.True(await HookTestSupport.WaitUntilAsync(
            () => File.Exists(pidFile) && File.ReadAllText(pidFile).Trim().Length > 0, TimeSpan.FromSeconds(30)));
        var pid = int.Parse(File.ReadAllText(pidFile).Trim());
        Assert.False(HookTestSupport.ProcessIsGone(pid));

        var result = await _host.Jobs.DiscardAsync(job.Id);

        Assert.True(result.Success, result.Message);
        Assert.True(await HookTestSupport.WaitUntilAsync(() => HookTestSupport.ProcessIsGone(pid), TimeSpan.FromSeconds(10)));
        Assert.False(Directory.Exists(job.WorktreePath));
        Assert.Equal(AgentTaskStatus.Cancelled, job.Status);
    }
}
