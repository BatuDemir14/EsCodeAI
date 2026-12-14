using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Infrastructure.LanguageServers;
using EsCode.Tests.Agent;
using EsCode.Tests.Agent.Regression;

namespace EsCode.Tests.LanguageServers;

/// <summary>
/// The manager against the fake language server (a real child process over stdio): start → didOpen → diagnostics
/// → stop, approval gating, missing servers, crashes, idle shutdown and process clean-up.
/// </summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class LanguageServerManagerTests : IDisposable
{
    private readonly List<AgentTestHost> _hosts = [];

    private async Task<(AgentTestHost Host, ILanguageServerManager Manager)> CreateAsync(
        LanguageServerOptions options, string policy = "auto_build")
    {
        var host = new AgentTestHost(languageServers: options);
        _hosts.Add(host);
        await host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = policy);
        return (host, host.Get<ILanguageServerManager>());
    }

    private static async Task<LanguageServerStatusInfo> StatusAsync(ILanguageServerManager manager, string root, string language) =>
        (await manager.GetStatusAsync(root)).Single(s => s.Language == language);

    [Fact]
    public async Task Start_DidOpen_DiagnosticsReceived_Stop_LeavesNoProcess()
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript()));
        host.WriteFile("src/a.ts", "const ok = 1;\nconst bad = ERROR;\n");
        var changes = new List<DiagnosticsChange>();
        using var subscription = manager.Subscribe(c => { lock (changes) changes.Add(c); });

        var sync = await manager.SyncDocumentAsync(host.Workspace, "src/a.ts", DiagnosticsTrigger.Editor);

        Assert.True(sync.Accepted, sync.Reason);
        var published = await sync.NextPublish!.WaitAsync(TimeSpan.FromSeconds(30));
        var error = Assert.Single(published);
        Assert.Equal((2, 13, "error", "9999", "fake"), (error.Line, error.Column, error.Severity, error.Code, error.Source));
        Assert.Equal("src/a.ts", Assert.Single(manager.GetDiagnostics(host.Workspace)).Path);
        lock (changes) Assert.Contains(changes, c => c.Type == "diagnostics" && c.Path == "src/a.ts" && c.Diagnostics!.Count == 1);

        var running = await StatusAsync(manager, host.Workspace, "typescript");
        Assert.Equal(LanguageServerStates.Running, running.State);
        var pid = Assert.IsType<int>(running.ProcessId);

        await manager.StopAsync(host.Workspace);

        Assert.True(await Poll.UntilAsync(() => Poll.ProcessIsGone(pid)), "the server process is still running");
        Assert.Empty(manager.GetDiagnostics(host.Workspace));
        lock (changes) Assert.Contains(changes, c => c.Type == "diagnostics" && c.Path == "src/a.ts" && c.Diagnostics!.Count == 0);
    }

    [Fact]
    public async Task AnEditIsSentAsDidChange_AndTheNewDiagnosticsReplaceTheOld()
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript()));
        host.WriteFile("a.ts", "ERROR\nERROR\n");
        await (await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Editor)).NextPublish!.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(2, manager.GetDiagnostics(host.Workspace, "a.ts").Single().Diagnostics.Count);

        host.WriteFile("a.ts", "fine\nWARN\n");
        var after = await (await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Editor)).NextPublish!.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("warning", Assert.Single(after).Severity);
        Assert.Equal("warning", manager.GetDiagnostics(host.Workspace, "a.ts").Single().Diagnostics.Single().Severity);
    }

    [Fact]
    public async Task NotInstalledServer_ReportsNotInstalled_WithInstallHint_AndNeverThrows()
    {
        var missing = LanguageServerCatalog.CSharp with { Command = "escode-no-such-language-server-" + Guid.NewGuid().ToString("N")[..6] };
        var (host, manager) = await CreateAsync(FakeServer.Options(missing));
        host.WriteFile("Program.cs", "class P {}");

        var status = await StatusAsync(manager, host.Workspace, "csharp");
        var sync = await manager.SyncDocumentAsync(host.Workspace, "Program.cs", DiagnosticsTrigger.Agent);

        Assert.Equal(LanguageServerStates.NotInstalled, status.State);
        Assert.Equal("dotnet tool install --global csharp-ls", status.InstallHint);
        Assert.False(sync.Accepted);
        Assert.Empty(manager.GetDiagnostics(host.Workspace));
        await Assert.ThrowsAsync<ArgumentException>(() => manager.StartAsync(host.Workspace, "cobol"));
    }

    [Fact]
    public async Task AskPolicy_NeverStartsAServerByItself_ButTheUsersStartDoes()
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript()), policy: "ask");
        host.WriteFile("a.ts", "ERROR");

        Assert.Equal(LanguageServerStates.ApprovalRequired, (await StatusAsync(manager, host.Workspace, "typescript")).State);
        var agentSync = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Agent);
        var editorSync = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Editor);
        Assert.False(agentSync.Accepted);
        Assert.False(editorSync.Accepted);
        Assert.Null((await StatusAsync(manager, host.Workspace, "typescript")).ProcessId);

        var afterStart = await manager.StartAsync(host.Workspace, "typescript");
        Assert.Contains(afterStart, s => s.Language == "typescript" && s.State is LanguageServerStates.Starting or LanguageServerStates.Running);

        var sync = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Agent);
        Assert.True(sync.Accepted);
        Assert.Single(await sync.NextPublish!.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task AgentTrigger_RespectsTheAgentTerminalSwitch()
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript()), policy: "auto_all");
        await host.UpdateSettingsAsync(s => s.AllowAgentTerminal = false);
        host.WriteFile("a.ts", "ERROR");

        var sync = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Agent, await ModeContextAsync(host, "agent"));

        Assert.False(sync.Accepted);
        Assert.Equal(LanguageServerSkipReasons.ModeMayNotStart, sync.Reason);
        Assert.Null((await StatusAsync(manager, host.Workspace, "typescript")).ProcessId);
    }

    internal static async Task<ToolExecutionContext> ModeContextAsync(AgentTestHost host, string modeId)
    {
        var mode = await host.Get<IModePolicyService>().GetModeAsync(modeId);
        var settings = await host.Get<ISettingsService>().GetSettingsAsync();
        return new ToolExecutionContext(host.Workspace, mode, settings);
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("ask")]
    [InlineData(RegressionModes.CustomReader)]
    public async Task ModesWithoutTerminalPermission_CannotStartAServer_EvenWhenThePolicyWouldAllowIt(string modeId)
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript()), policy: "auto_all");
        await RegressionModes.RegisterCustomModesAsync(host);
        host.WriteFile("a.ts", "ERROR");

        var sync = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Agent, await ModeContextAsync(host, modeId));
        var withoutContext = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Agent);

        Assert.False(sync.Accepted);
        Assert.Equal(LanguageServerSkipReasons.ModeMayNotStart, sync.Reason);
        Assert.False(withoutContext.Accepted);
        var status = await StatusAsync(manager, host.Workspace, "typescript");
        Assert.Null(status.ProcessId);
        Assert.Equal(LanguageServerStates.Idle, status.State);
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("ask")]
    [InlineData(RegressionModes.CustomReader)]
    public async Task ReadOnlyModes_StillGetDiagnosticsFromAServerTheUserStarted(string modeId)
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript()), policy: "ask");
        await RegressionModes.RegisterCustomModesAsync(host);
        host.WriteFile("a.ts", "ERROR");
        await manager.StartAsync(host.Workspace, "typescript");

        var sync = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Agent, await ModeContextAsync(host, modeId));

        Assert.True(sync.Accepted, sync.Reason);
        Assert.Single(await sync.NextPublish!.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task AgentModeWithTerminalPermission_StartsAServer_WhenThePolicyAllows_AndNotUnderAsk()
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript()), policy: "ask");
        host.WriteFile("a.ts", "ERROR");
        var agent = await ModeContextAsync(host, "agent");

        var underAsk = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Agent, agent);
        Assert.False(underAsk.Accepted);
        Assert.Equal(LanguageServerSkipReasons.ApprovalRequired, underAsk.Reason);
        Assert.Equal(LanguageServerStates.ApprovalRequired, (await StatusAsync(manager, host.Workspace, "typescript")).State);

        await host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_build");
        var allowed = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Agent, agent);
        await RegressionModes.RegisterCustomModesAsync(host);
        host.WriteFile("b.ts", "ERROR");
        var builder = await manager.SyncDocumentAsync(host.Workspace, "b.ts", DiagnosticsTrigger.Agent, await ModeContextAsync(host, RegressionModes.CustomBuilder));
        Assert.True(builder.Accepted, builder.Reason); // a custom mode with terminal permission is treated like Agent

        Assert.True(allowed.Accepted, allowed.Reason);
        Assert.Single(await allowed.NextPublish!.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task DiagnosticsForFilesOutsideTheWorkspace_AreDropped()
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript("--outside")));
        host.WriteFile("a.ts", "ERROR");

        await (await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Editor)).NextPublish!.WaitAsync(TimeSpan.FromSeconds(30));
        // The outside publish is sent right after the inside one; a second sync orders after it.
        await (await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Editor)).NextPublish!.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["a.ts"], manager.GetDiagnostics(host.Workspace).Select(f => f.Path).ToArray());
    }

    [Fact]
    public async Task PathsOutsideTheRoot_AreNeverSent()
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript()));

        var sync = await manager.SyncDocumentAsync(host.Workspace, "../escape.ts", DiagnosticsTrigger.Agent);

        Assert.False(sync.Accepted);
        Assert.Null((await StatusAsync(manager, host.Workspace, "typescript")).ProcessId);
    }

    [Fact]
    public async Task ACrashingServer_IsRestartedOnce_ThenMarkedFailed()
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript("--crash-on-open")));
        var states = new List<string>();
        using var subscription = manager.Subscribe(c =>
        {
            if (c.Type == "status") lock (states) states.AddRange(c.Servers!.Select(s => s.State + ":" + s.Message));
        });
        host.WriteFile("a.ts", "ERROR");

        var sync = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Editor);

        Assert.True(sync.Accepted);
        Assert.True(await Poll.UntilAsync(async () => (await StatusAsync(manager, host.Workspace, "typescript")).State == LanguageServerStates.Failed),
            "the crashing server was not marked failed");
        lock (states) Assert.Contains(states, s => s.Contains("yeniden başlatılıyor (1/1)", StringComparison.Ordinal));
        Assert.False(sync.NextPublish!.IsCompleted);
        // A failed server is not started again by edits; only the user's explicit start retries it.
        Assert.False((await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Agent)).Accepted);
    }

    [Fact]
    public async Task AnUnresponsiveServer_NeverBlocksTheSync()
    {
        var (host, manager) = await CreateAsync(FakeServer.Options(FakeServer.TypeScript("--hang")));
        host.WriteFile("a.ts", "ERROR");

        var sync = await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Editor).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(sync.Accepted);
        await Assert.ThrowsAsync<TimeoutException>(() => sync.NextPublish!.WaitAsync(TimeSpan.FromMilliseconds(300)));
        Assert.Equal(LanguageServerStates.Starting, (await StatusAsync(manager, host.Workspace, "typescript")).State);
    }

    [Fact]
    public async Task IdleServers_AreShutDown()
    {
        var options = FakeServer.Options(FakeServer.TypeScript());
        var (host, manager) = await CreateAsync(new LanguageServerOptions
        {
            Servers = options.Servers,
            ExtraSearchDirectories = [],
            // Zero, not 1 ms: Environment.TickCount64 advances in ~15.6 ms steps on Windows, so a server used in the
            // same tick as the idle check would not count as idle after 1 ms. With zero every server is idle.
            IdleTimeout = TimeSpan.Zero
        });
        host.WriteFile("a.ts", "ERROR");
        await (await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Editor)).NextPublish!.WaitAsync(TimeSpan.FromSeconds(30));
        var pid = (await StatusAsync(manager, host.Workspace, "typescript")).ProcessId!.Value;

        await ((LanguageServerManager)manager).StopIdleAsync();

        Assert.True(await Poll.UntilAsync(() => Poll.ProcessIsGone(pid)));
        var status = await StatusAsync(manager, host.Workspace, "typescript");
        Assert.Equal(LanguageServerStates.Stopped, status.State);

        // The next file starts it again.
        Assert.True((await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Editor)).Accepted);
    }

    [Fact]
    public async Task DisposingTheApp_KillsEveryServerProcess()
    {
        var host = new AgentTestHost(languageServers: FakeServer.Options(FakeServer.TypeScript(), FakeServer.CSharp()));
        await host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_build");
        var manager = host.Get<ILanguageServerManager>();
        host.WriteFile("a.ts", "ERROR");
        host.WriteFile("B.cs", "ERROR");
        await (await manager.SyncDocumentAsync(host.Workspace, "a.ts", DiagnosticsTrigger.Editor)).NextPublish!.WaitAsync(TimeSpan.FromSeconds(30));
        await (await manager.SyncDocumentAsync(host.Workspace, "B.cs", DiagnosticsTrigger.Editor)).NextPublish!.WaitAsync(TimeSpan.FromSeconds(30));
        var pids = (await manager.GetStatusAsync(host.Workspace)).Select(s => s.ProcessId!.Value).ToList();
        Assert.Equal(2, pids.Distinct().Count());

        host.Dispose(); // the DI container disposes the manager, as on app exit

        foreach (var pid in pids)
        {
            Assert.True(await Poll.UntilAsync(() => Poll.ProcessIsGone(pid)), $"server process {pid} outlived the app");
        }
    }

    [Fact]
    public async Task ServerEnvironment_HasNoEsCodeTokensOrProviderKeys()
    {
        var environment = new Dictionary<string, string?>
        {
            ["PATH"] = "/bin",
            ["HOME"] = "/home/u",
            ["ESCODE_API_TOKEN"] = "t",
            ["ESCODE_DATA_DIR"] = "d",
            ["OPENAI_API_KEY"] = "k",
            ["ANTHROPIC_API_KEY"] = "k",
            ["GITHUB_TOKEN"] = "k",
            ["MY_SECRET"] = "k"
        };

        LanguageServerEnvironment.Scrub(environment);

        Assert.Equal(["DOTNET_CLI_TELEMETRY_OPTOUT", "DOTNET_NOLOGO", "HOME", "NO_COLOR", "PATH"], environment.Keys.Order(StringComparer.Ordinal).ToArray());
        await Task.CompletedTask;
    }

    public void Dispose()
    {
        foreach (var host in _hosts) host.Dispose();
    }
}
