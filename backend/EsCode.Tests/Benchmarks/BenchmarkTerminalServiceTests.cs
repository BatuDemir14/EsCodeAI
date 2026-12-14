using EsCode.Application.Interfaces;
using EsCode.Benchmarks.Running;
using EsCode.Benchmarks.Verification;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

namespace EsCode.Tests.Benchmarks;

/// <summary>
/// How the benchmark starts commands: approved ones as argument arrays with a scrubbed environment, a
/// timeout and a tree kill; anything not approved is never started.
/// </summary>
public sealed class BenchmarkTerminalServiceTests : IDisposable
{
    private const string SecretVariable = "ESCODE_BENCH_TEST_API_KEY";
    private const string SecretValue = "sk-test-terminal-9f3a7c21";

    private readonly BenchmarkRunRoot _root = BenchmarkRunRoot.Create();
    private readonly BenchmarkSandbox _sandbox;
    private readonly Toolchain? _node = new ToolchainLocator().Find("node");

    public BenchmarkTerminalServiceTests() => _sandbox = _root.CreateSandbox("terminal");

    private BenchmarkTerminalService Service(bool allowAgentCode, ITerminalService? inner = null) => new(
        inner ?? new RecordingTerminal(),
        BenchmarkApprovalPolicy.ForToolchain("node", allowAgentCode),
        _sandbox);

    [Fact]
    public async Task CommandsThatAreNotApproved_AreNeverStarted()
    {
        var inner = new RecordingTerminal();
        var service = Service(allowAgentCode: true, inner);

        foreach (var command in new[] { "npm install", "curl https://example.invalid", "node -e x", "bash x.sh", "node x.js; echo y" })
        {
            var result = await service.RunCommandAsync(_sandbox.Workspace, command);
            Assert.Equal(BenchmarkTerminalService.RefusedExitCode, result.ExitCode);
            Assert.Contains("was not started", result.StdErr, StringComparison.Ordinal);
        }
        Assert.Equal(0, inner.Runs);
    }

    [Fact]
    public async Task AgentWrittenCode_IsNotStarted_WithoutTheExplicitPermission()
    {
        File.WriteAllText(Path.Combine(_sandbox.Workspace, "marker.js"), "require('fs').writeFileSync('ran.txt', 'x');");

        var result = await Service(allowAgentCode: false).RunCommandAsync(_sandbox.Workspace, "node marker.js");

        Assert.Equal(BenchmarkTerminalService.RefusedExitCode, result.ExitCode);
        Assert.Contains("--allow-agent-code", result.StdErr, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_sandbox.Workspace, "ran.txt")));
    }

    [Fact]
    public async Task AWorkingDirectoryOutsideTheWorkspace_IsRefused()
    {
        var result = await Service(allowAgentCode: true).RunCommandAsync(Path.GetTempPath(), "node --check x.js");
        Assert.Equal(BenchmarkTerminalService.RefusedExitCode, result.ExitCode);
    }

    [Fact]
    public async Task ApprovedCommands_RunWithAScrubbedEnvironment_InsideTheSandbox()
    {
        if (_node is null) return; // toolchain missing on this machine

        File.WriteAllText(
            Path.Combine(_sandbox.Workspace, "env.js"),
            "console.log(JSON.stringify({ keys: Object.keys(process.env), home: process.env.HOME, tmp: process.env.TMPDIR, cwd: process.cwd(), argv: process.argv.slice(2) }));");

        Environment.SetEnvironmentVariable(SecretVariable, SecretValue);
        TerminalCommandResult result;
        try
        {
            result = await Service(allowAgentCode: true).RunCommandAsync(_sandbox.Workspace, "node env.js one two");
        }
        finally
        {
            Environment.SetEnvironmentVariable(SecretVariable, null);
        }

        Assert.True(result.ExitCode == 0, result.StdErr);
        Assert.DoesNotContain(SecretVariable, result.StdOut, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretValue, result.StdOut, StringComparison.Ordinal);
        Assert.DoesNotContain("TOKEN", result.StdOut, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SECRET", result.StdOut, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ESCODE_DATA_DIR", result.StdOut, StringComparison.Ordinal);

        var json = System.Text.Json.JsonElement.Parse(result.StdOut);
        Assert.Equal(_sandbox.ScratchDirectory, json.GetProperty("home").GetString());
        Assert.Equal(_sandbox.ScratchDirectory, json.GetProperty("tmp").GetString());
        Assert.Equal(new[] { "one", "two" }, json.GetProperty("argv").EnumerateArray().Select(a => a.GetString()).ToArray());
        Assert.EndsWith(Path.GetFileName(_sandbox.Workspace), json.GetProperty("cwd").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApprovedCommands_AreKilledAtTheTimeout()
    {
        if (_node is null) return; // toolchain missing on this machine

        File.WriteAllText(Path.Combine(_sandbox.Workspace, "hang.js"), "setInterval(() => {}, 1000);");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = await Service(allowAgentCode: true).RunCommandAsync(_sandbox.Workspace, "node hang.js", timeoutSeconds: 2);

        Assert.True(result.TimedOut);
        Assert.NotEqual(0, result.ExitCode);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void TheScrubbedEnvironment_KeepsOnlyWhatAToolchainNeeds()
    {
        var environment = new Dictionary<string, string?>
        {
            ["OPENAI_API_KEY"] = SecretValue,
            ["GITHUB_TOKEN"] = "ghp_x",
            ["HOME"] = "/home/someone",
            ["ESCODE_DATA_DIR"] = "/somewhere"
        };

        ScrubbedProcess.ApplyEnvironment(environment, _sandbox.ScratchDirectory);

        Assert.DoesNotContain("OPENAI_API_KEY", environment.Keys);
        Assert.DoesNotContain("GITHUB_TOKEN", environment.Keys);
        Assert.DoesNotContain("ESCODE_DATA_DIR", environment.Keys);
        Assert.DoesNotContain(environment.Values, v => v == SecretValue);
        Assert.Equal(_sandbox.ScratchDirectory, environment["HOME"]);
        Assert.Equal(_sandbox.ScratchDirectory, environment["USERPROFILE"]);
        Assert.Equal(_sandbox.ScratchDirectory, environment["TMPDIR"]);
        Assert.Equal(_sandbox.ScratchDirectory, environment["TEMP"]);
        Assert.True(environment.ContainsKey("PATH"));
    }

    public void Dispose() => _root.Dispose();

    /// <summary>Stands in for the application's terminal: answers the classification questions and counts runs.</summary>
    private sealed class RecordingTerminal : ITerminalService
    {
        public int Runs { get; private set; }

        public bool IsReadOnlyCommand(string commandLine) => false;
        public bool IsSafeBuildOrCheckCommand(string commandLine) => false;
        public bool IsLongRunningDevServerCommand(string commandLine) => false;
        public bool IsDeniedCommand(string commandLine, AppSettings settings) => false;

        public Task<TerminalCommandResult> RunCommandAsync(
            string workspaceRoot, string commandLine, int timeoutSeconds = 60, CancellationToken ct = default)
        {
            Runs++;
            return Task.FromResult(new TerminalCommandResult());
        }
    }
}
