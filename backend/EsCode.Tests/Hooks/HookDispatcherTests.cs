using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Hooks;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Hooks;
using EsCode.Infrastructure.Persistence;
using EsCode.Infrastructure.Terminal;

namespace EsCode.Tests.Hooks;

/// <summary>
/// What the dispatcher hands to the process runner (no process is started): argument arrays and never a shell for
/// project hooks, placeholders as single arguments, the working folder inside the root, and how exit codes,
/// start failures and timeouts are interpreted per event (fail closed only where the issue leaves it open).
/// </summary>
public sealed class HookDispatcherTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "EsCodeHookDispatch_" + Guid.NewGuid().ToString("N")[..10]);
    private readonly string _data;
    private readonly string _workspace;
    private readonly FakeRunner _runner = new();
    private readonly HookCatalogService _catalog;

    public HookDispatcherTests()
    {
        _data = Path.Combine(_temp, "data");
        _workspace = Path.Combine(_temp, "ws");
        Directory.CreateDirectory(_data);
        Directory.CreateDirectory(Path.Combine(_workspace, ".escode"));
        Directory.CreateDirectory(Path.Combine(_workspace, "tools"));
        var paths = new AppDataPaths(_data, isOverridden: true);
        _catalog = new HookCatalogService(paths, new JsonHookStateStore(paths));
    }

    private HookDispatcher Dispatcher(bool enabled = true) => new(
        _catalog, _runner, new ProcessTerminalService(null!), new AppDataPaths(_data, isOverridden: true),
        enabled ? HookOptions.Default : HookOptions.Disabled);

    private HookInvocation Invocation(string hookEvent, bool readOnly = false, string? toolName = "write_file") => new(
        hookEvent, Workspace.SingleRoot(_workspace), new AppSettings(), "s1", readOnly, toolName, "{\"path\":\"a.ts\"}",
        FilePaths: [Path.Combine(_workspace, "a b; $(x).ts")]);

    private void UserFile(string json) => File.WriteAllText(Path.Combine(_data, "hooks.json"), json);

    private void WorkspaceFile(string json, bool approve = true)
    {
        File.WriteAllText(Path.Combine(_workspace, ".escode", "hooks.json"), json);
        if (approve) Assert.True(_catalog.Approve(_workspace, _catalog.Load([_workspace]).Files.Single().Fingerprint));
    }

    [Fact]
    public async Task AWorkspaceHook_RunsAsAnArgumentArray_InsideTheRoot_WithThePathAsOneArgument()
    {
        WorkspaceFile("""{ "hooks": { "PreToolUse": [ { "command": "node", "args": ["check.js", "--file=$ESCODE_FILE_PATH"], "cwd": "tools" } ] } }""");

        await Dispatcher().RunAsync(Invocation(HookEvents.PreToolUse));

        var spec = Assert.Single(_runner.Specs);
        Assert.Null(spec.ShellCommandLine);
        Assert.Equal("node", spec.FileName);
        Assert.Equal(["check.js", $"--file={Path.Combine(_workspace, "a b; $(x).ts")}"], spec.Arguments);
        Assert.Equal(Path.Combine(WorkspacePathGuard.ResolveRealPath(_workspace)!, "tools"), spec.WorkingDirectory);
        Assert.Equal(TimeSpan.FromSeconds(30), spec.Timeout);
        Assert.Contains("\"toolInput\":{\"path\":\"a.ts\"}", spec.StandardInput);
    }

    [Fact]
    public async Task ARelativeProgram_IsResolvedAgainstTheHooksWorkingFolder()
    {
        WorkspaceFile("""{ "hooks": { "Stop": [ { "command": "./tools/check" } ] } }""");

        await Dispatcher().RunAsync(Invocation(HookEvents.Stop, toolName: null));

        Assert.Equal(Path.Combine(WorkspacePathGuard.ResolveRealPath(_workspace)!, "tools", "check"), Assert.Single(_runner.Specs).FileName);
    }

    [Fact]
    public async Task OnlyTheUsersOwnHook_MayUseTheShell()
    {
        UserFile("""{ "hooks": { "Stop": [ { "command": "echo \"$ESCODE_WORKSPACE\" > out.txt", "shell": true } ] } }""");

        await Dispatcher().RunAsync(Invocation(HookEvents.Stop, toolName: null));

        Assert.Equal("echo \"$ESCODE_WORKSPACE\" > out.txt", Assert.Single(_runner.Specs).ShellCommandLine);
    }

    [Fact]
    public async Task UnapprovedOrReadOnly_WorkspaceHooksAreNotRun_UserHooksAre()
    {
        WorkspaceFile("""{ "hooks": { "Stop": [ { "command": "node ws.js" } ] } }""", approve: false);
        UserFile("""{ "hooks": { "Stop": [ { "command": "node user.js" } ] } }""");

        await Dispatcher().RunAsync(Invocation(HookEvents.Stop, toolName: null));
        Assert.Equal(["user.js"], _runner.Specs.Select(s => s.Arguments[0]));

        _catalog.Approve(_workspace, _catalog.Load([_workspace]).Files.Single(f => f.RootPath is not null).Fingerprint);
        _runner.Specs.Clear();
        await Dispatcher().RunAsync(Invocation(HookEvents.Stop, readOnly: true, toolName: null));
        Assert.Equal(["user.js"], _runner.Specs.Select(s => s.Arguments[0]));

        _runner.Specs.Clear();
        await Dispatcher().RunAsync(Invocation(HookEvents.Stop, toolName: null));
        Assert.Equal(["user.js", "ws.js"], _runner.Specs.Select(s => s.Arguments[0]));
    }

    [Fact]
    public async Task WhenHooksAreOff_NothingRuns()
    {
        UserFile("""{ "hooks": { "Stop": [ { "command": "node user.js" } ] } }""");

        var result = await Dispatcher(enabled: false).RunAsync(Invocation(HookEvents.Stop, toolName: null));

        Assert.Empty(_runner.Specs);
        Assert.Same(HookDispatchResult.None, result);
    }

    public static TheoryData<string, int?, bool, string?, bool> Outcomes => new()
    {
        // event, exit code (null = timed out), start error, expected outcome, blocked
        { HookEvents.PreToolUse, 0, false, HookOutcomes.Ok, false },
        { HookEvents.PreToolUse, 2, false, HookOutcomes.Blocked, true },
        { HookEvents.PreToolUse, 1, false, HookOutcomes.Warning, false },
        { HookEvents.PreToolUse, null, false, HookOutcomes.Timeout, true },
        { HookEvents.PreToolUse, null, true, HookOutcomes.Error, true },
        { HookEvents.PostToolUse, 2, false, HookOutcomes.Blocked, false },
        { HookEvents.PostToolUse, null, false, HookOutcomes.Timeout, false },
        { HookEvents.PostToolUse, null, true, HookOutcomes.Error, false },
        { HookEvents.Stop, 2, false, HookOutcomes.Blocked, true },
        { HookEvents.Stop, null, false, HookOutcomes.Timeout, false },
        { HookEvents.UserPromptSubmit, 2, false, HookOutcomes.Blocked, true },
        { HookEvents.UserPromptSubmit, 7, false, HookOutcomes.Warning, false }
    };

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task ExitCodes_StartFailuresAndTimeouts_AreInterpretedPerEvent(
        string hookEvent, int? exitCode, bool startError, string? outcome, bool blocked)
    {
        UserFile($$"""{ "hooks": { "{{hookEvent}}": [ { "command": "node h.js" } ] } }""");
        _runner.Next = new HookProcessResult(exitCode, "out", "err", exitCode is null && !startError, 5, startError ? "not found" : null);

        var result = await Dispatcher().RunAsync(Invocation(hookEvent));

        Assert.Equal(outcome, Assert.Single(result.Runs).Outcome);
        Assert.Equal(blocked, result.Blocked);
    }

    [Fact]
    public async Task PostToolUse_StdoutOfASuccessfulHook_IsTheFeedback()
    {
        UserFile("""{ "hooks": { "PostToolUse": [ { "command": "node h.js" } ] } }""");
        _runner.Next = new HookProcessResult(0, "formatted a.ts", "", false, 5);

        var result = await Dispatcher().RunAsync(Invocation(HookEvents.PostToolUse));

        Assert.False(result.Blocked);
        Assert.Equal("formatted a.ts", result.Feedback);
    }

    [Fact]
    public async Task TheFirstBlock_EndsTheEvent()
    {
        UserFile("""{ "hooks": { "PreToolUse": [ { "command": "node one.js" }, { "command": "node two.js" } ] } }""");
        _runner.Next = new HookProcessResult(2, "", "stop", false, 5);

        var result = await Dispatcher().RunAsync(Invocation(HookEvents.PreToolUse));

        Assert.True(result.Blocked);
        Assert.Single(_runner.Specs);
        Assert.Equal("stop", result.Reason);
    }

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); }
        catch (IOException) { }
    }

    private sealed class FakeRunner : IHookProcessRunner
    {
        public List<HookProcessSpec> Specs { get; } = [];
        public HookProcessResult Next { get; set; } = new(0, string.Empty, string.Empty, false, 1);

        public Task<HookProcessResult> RunAsync(HookProcessSpec spec, CancellationToken ct = default)
        {
            Specs.Add(spec);
            return Task.FromResult(Next);
        }
    }
}
