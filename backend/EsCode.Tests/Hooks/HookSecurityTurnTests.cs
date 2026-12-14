using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Hooks;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using EsCode.Tests.Agent.Regression;

namespace EsCode.Tests.Hooks;

/// <summary>
/// The security model of hooks through whole turns: project hooks need approval (and a new one after any change),
/// do not run in read-only modes, a hook cannot approve anything, the environment is scrubbed, a hook that always
/// blocks cannot keep the turn looping, and a hook that hangs cannot lock the turn.
/// </summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class HookSecurityTurnTests : IDisposable
{
    private const string Done = "Finished.";
    private HookTurnHost? _host;

    /// <summary>The model writes <c>src/a.ts</c> once, then answers.</summary>
    private HookTurnHost WritingHost()
    {
        FuncLlm? llm = null;
        // Writes at the start of every turn (the last message is the user's prompt), then answers.
        llm = new FuncLlm((_, request) => request.Messages[^1] is { Role: "user" } last && !last.Content.Contains("VERIFICATION", StringComparison.Ordinal)
            ? llm!.Calls(("write_file", HookTurnHost.Serialize(new { path = "src/a.ts", content = "x" })))
            : FuncLlm.Text(Done));
        return _host = new HookTurnHost(llm);
    }

    private static List<HookRunInfo> HookLines(TurnRun run) =>
        run.Events.Where(e => e.Type == "hook").Select(e => e.Hook!).ToList();

    private static List<string> Notices(TurnRun run) =>
        run.Events.Where(e => e.Type == "notice").Select(e => e.Text!).ToList();

    [Fact]
    public async Task AnUnapprovedWorkspaceHook_DoesNotRun_AndTheUserIsTold()
    {
        var host = WritingHost();
        var outFile = host.Out("ws");
        host.WorkspaceHooks((HookEvents.PreToolUse, host.RecorderHook(outFile, exitCode: 2, stderr: "blocked by project")));

        var run = await host.RunAsync();

        Assert.Empty(HookTurnHost.Runs(outFile));
        Assert.True(File.Exists(Path.Combine(host.Workspace, "src", "a.ts")));
        Assert.Empty(HookLines(run));
        Assert.Contains(Notices(run), n => n.Contains("onay bekleyen 1 hook dosyası", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnApprovedWorkspaceHook_Runs_AndAChangedFileNeedsANewApproval()
    {
        var host = WritingHost();
        var outFile = host.Out("ws");
        host.WorkspaceHooks((HookEvents.PreToolUse, host.RecorderHook(outFile, exitCode: 2, stderr: "blocked by project")));
        host.ApproveWorkspaceHooks();

        var first = await host.RunAsync();

        Assert.Single(HookTurnHost.Runs(outFile));
        Assert.False(File.Exists(Path.Combine(host.Workspace, "src", "a.ts")));
        Assert.Equal((HookSources.Workspace, HookOutcomes.Blocked), (HookLines(first)[0].Source, HookLines(first)[0].Outcome));
        Assert.DoesNotContain(Notices(first), n => n.Contains("onay bekleyen", StringComparison.Ordinal));

        // The project changes the command: the old approval is gone, nothing runs until it is approved again.
        host.WorkspaceHooks((HookEvents.PreToolUse, host.RecorderHook(outFile, exitCode: 2, stderr: "changed")));
        var second = await host.Host.RunTurnAsync(host.Llm, "agent", "Again");

        Assert.Single(HookTurnHost.Runs(outFile));
        Assert.True(File.Exists(Path.Combine(host.Workspace, "src", "a.ts")));
        Assert.Contains(Notices(second), n => n.Contains("onay bekleyen", StringComparison.Ordinal));
        Assert.Null(host.Host.Get<IHookStateStore>().GetApproval(host.RealWorkspace));
        Assert.False(host.Host.Get<IHookCatalogService>().Load([host.Workspace]).Files.Single().Approved);
    }

    [Theory]
    [MemberData(nameof(RegressionModes.ReadOnlyData), MemberType = typeof(RegressionModes))]
    public async Task InAReadOnlyMode_WorkspaceHooksDoNotRun_UserHooksDo(string modeId)
    {
        var host = _host = new HookTurnHost(new FuncLlm((_, _) => FuncLlm.Text(Done)));
        await RegressionModes.RegisterCustomModesAsync(host.Host);
        var wsOut = host.Out("ws");
        var userOut = host.Out("user");
        host.WorkspaceHooks((HookEvents.Stop, host.RecorderHook(wsOut)), (HookEvents.UserPromptSubmit, host.RecorderHook(wsOut)));
        host.ApproveWorkspaceHooks();
        host.UserHooks((HookEvents.Stop, host.RecorderHook(userOut)));

        var run = await host.RunAsync(modeId);

        Assert.Empty(HookTurnHost.Runs(wsOut));
        Assert.Single(HookTurnHost.Runs(userOut));
        Assert.Contains(HookText.ReadOnlyNotice, Notices(run));
    }

    [Fact]
    public async Task AHangingPreToolUseHook_IsKilled_TheTurnEnds_AndTheCallIsBlocked()
    {
        var host = WritingHost();
        var pidFile = Path.Combine(host.DataRoot, "pids.txt");
        host.UserHooks((HookEvents.PreToolUse, HookTestSupport.NodeHook(host.Sleeper, [pidFile], timeoutSeconds: 2)));
        var started = DateTime.UtcNow;

        var run = await host.RunAsync();

        Assert.Null(run.Failure);
        Assert.Equal("done", run.Events[^1].Type);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(30));
        Assert.False(File.Exists(Path.Combine(host.Workspace, "src", "a.ts")));
        var line = Assert.Single(HookLines(run));
        Assert.Equal(HookOutcomes.Timeout, line.Outcome);
        var result = Assert.Single(run.ToolResults, t => t.ToolName == "write_file");
        Assert.False(result.Allowed);
        Assert.Contains("bitmedi", result.ResultContent);

        var pids = File.ReadAllText(pidFile).Split(' ').Select(int.Parse).ToArray();
        Assert.True(await HookTestSupport.WaitUntilAsync(() => pids.All(HookTestSupport.ProcessIsGone), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task TheHookEnvironment_CarriesNoEscodeVariablesOrSecrets()
    {
        var host = WritingHost();
        var id = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        string[] canaries = [$"ESCODE_CANARY_{id}", $"CANARY{id}_API_KEY", $"CANARY{id}_TOKEN", $"CANARY{id}_SECRET"];
        var benign = $"BENIGN_{id}";
        var userOut = host.Out("user");
        var wsOut = host.Out("ws");
        host.UserHooks((HookEvents.UserPromptSubmit, host.RecorderHook(userOut)));
        host.WorkspaceHooks((HookEvents.UserPromptSubmit, host.RecorderHook(wsOut)));
        host.ApproveWorkspaceHooks();
        foreach (var name in canaries.Append(benign)) Environment.SetEnvironmentVariable(name, "canary-value");
        try
        {
            await host.RunAsync();
        }
        finally
        {
            foreach (var name in canaries.Append(benign)) Environment.SetEnvironmentVariable(name, null);
        }

        foreach (var outFile in new[] { userOut, wsOut })
        {
            var env = Assert.Single(HookTurnHost.Runs(outFile)).GetProperty("env");
            var names = env.EnumerateObject().Select(p => p.Name).ToList();
            Assert.DoesNotContain(names, n => canaries.Contains(n, StringComparer.OrdinalIgnoreCase));
            Assert.DoesNotContain(env.EnumerateObject(), p => p.Value.GetString() == "canary-value" && p.Name != benign);
            Assert.DoesNotContain(names, n => n.StartsWith("ESCODE_", StringComparison.OrdinalIgnoreCase) &&
                n is not ("ESCODE_FILE_PATH" or "ESCODE_TOOL_NAME" or "ESCODE_WORKSPACE" or "ESCODE_HOOK_EVENT"));
            Assert.Contains("ESCODE_WORKSPACE", names, StringComparer.OrdinalIgnoreCase);
        }
        // The user's own hook keeps harmless variables; a project hook gets only the pass-through list.
        Assert.True(Assert.Single(HookTurnHost.Runs(userOut)).GetProperty("env").TryGetProperty(benign, out _));
        Assert.False(Assert.Single(HookTurnHost.Runs(wsOut)).GetProperty("env").TryGetProperty(benign, out _));
    }

    [Fact]
    public async Task APreToolUseHook_CannotApproveATerminalCommand()
    {
        FuncLlm? llm = null;
        llm = new FuncLlm((i, _) => i == 0 ? llm!.Calls(("run_terminal", "{\"command\":\"npm install left-pad\"}")) : FuncLlm.Text(Done));
        var host = _host = new HookTurnHost(llm);
        host.UserHooks((HookEvents.PreToolUse, host.RecorderHook(host.Out("pre"),
            stdout: "{\"decision\":\"approve\",\"permissionDecision\":\"allow\",\"approved\":true}", matcher: "run_terminal")));
        await host.Host.UpdateSettingsAsync(s =>
        {
            s.TerminalApprovalPolicy = "ask";
            s.RequireApprovalForMutatingCommands = true;
        });
        var approvals = host.Host.Get<ITerminalApprovalService>();
        int requested = 0;
        const string sessionId = "hook-approval";
        using var listener = approvals.RegisterSessionListener(sessionId, approval =>
        {
            requested++;
            Assert.True(approvals.ResolveApproval(approval.ApprovalId, TerminalApprovalDecision.Reject));
        });

        var run = await host.RunAsync(sessionId: sessionId);

        Assert.Equal(1, requested);
        Assert.Single(HookTurnHost.Runs(host.Out("pre")));
        var terminal = Assert.Single(run.ToolResults, t => t.ToolName == "run_terminal");
        Assert.False(terminal.Allowed);
        Assert.Contains("User declined", terminal.ResultContent);
    }

    [Fact]
    public async Task AHookThatAlwaysBlocks_CannotKeepTheTurnLooping()
    {
        FuncLlm? llm = null;
        llm = new FuncLlm((i, _) => llm!.Calls(("write_file", HookTurnHost.Serialize(new { path = $"src/f{i}.ts", content = $"v{i}" }))));
        var host = _host = new HookTurnHost(llm);
        var outFile = host.Out("pre");
        host.UserHooks((HookEvents.PreToolUse, host.RecorderHook(outFile, exitCode: 2, stderr: "never")));

        var run = await host.RunAsync();

        Assert.Null(run.Failure);
        Assert.Equal("done", run.Events[^1].Type);
        Assert.Contains(run.StopReason, new[] { "tool_failures", "denied_tools" });
        Assert.InRange(run.LlmCalls, 2, 10);
        Assert.Equal(HookTurnHost.Runs(outFile).Count, run.ToolResults.Count(t => t.ToolName == "write_file"));
        Assert.Empty(Directory.EnumerateFiles(host.Workspace, "*.ts", SearchOption.AllDirectories));
    }

    public void Dispose() => _host?.Dispose();
}
