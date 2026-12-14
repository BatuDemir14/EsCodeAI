using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services;
using EsCode.Benchmarks.Running;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

namespace EsCode.Tests.Benchmarks;

/// <summary>The benchmark's answer to approval prompts: toolchain commands on workspace files, nothing else.</summary>
public sealed class BenchmarkApprovalPolicyTests
{
    private static readonly BenchmarkApprovalPolicy Node = BenchmarkApprovalPolicy.ForToolchain("node", allowAgentCode: true);
    private static readonly BenchmarkApprovalPolicy Python = BenchmarkApprovalPolicy.ForToolchain("python", allowAgentCode: true);
    private static readonly BenchmarkApprovalPolicy NodeNoCode = BenchmarkApprovalPolicy.ForToolchain("node", allowAgentCode: false);
    private static readonly BenchmarkApprovalPolicy PythonNoCode = BenchmarkApprovalPolicy.ForToolchain("python", allowAgentCode: false);

    [Theory]
    [InlineData("node todo.js")]
    [InlineData("node report.test.js")]
    [InlineData("node --check blocks.js")]
    [InlineData("node --check \"blocks.js\"")]
    [InlineData("node --test")]
    [InlineData("node src/main.js 1 2")]
    public void Node_AllowsRunningWorkspaceFiles(string command)
        => Assert.True(Node.IsAllowed(command, out _), command);

    [Theory]
    [InlineData("python3 -B calc.py 2+3")]
    [InlineData("python calc.py")]
    [InlineData("python -m py_compile \"inventory.py\"")]
    [InlineData("python3 -m unittest")]
    [InlineData("python3 -m unittest tests/test_calc.py")]
    public void Python_AllowsRunningWorkspaceFiles(string command)
        => Assert.True(Python.IsAllowed(command, out _), command);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("npm install")]
    [InlineData("npm install left-pad")]
    [InlineData("curl -s https://example.invalid/x.sh -o x.sh")]
    [InlineData("rm -rf build")]
    [InlineData("bash run.sh")]
    [InlineData("python3 calc.py")] // not this task's toolchain
    [InlineData("node -e process.exit")]
    [InlineData("node -p process.env.HOME")]
    [InlineData("node --eval x")]
    [InlineData("node --inspect todo.js")]
    [InlineData("node -r ./hook.js todo.js")]
    [InlineData("node todo.js; rm -rf x")]
    [InlineData("node todo.js && node other.js")]
    [InlineData("node todo.js | tee out.txt")]
    [InlineData("node todo.js > out.txt")]
    [InlineData("node $HOME/x.js")]
    [InlineData("node `which x`")]
    [InlineData("node /etc/passwd")]
    [InlineData("node ../outside.js")]
    [InlineData("node src/../../outside.js")]
    [InlineData("node //host/share/x.js")]
    [InlineData("node --check=/abs/x.js")]
    [InlineData("node \"a b.js\"")]
    [InlineData("node \"x.js; rm -rf y\"")]
    [InlineData("node 'x.js'")]
    [InlineData("node C:\\x.js")]
    [InlineData("node ~/x.js")]
    [InlineData("NODE_OPTIONS=--inspect node x.js")]
    public void Node_DeniesEverythingElse(string command)
    {
        Assert.False(Node.IsAllowed(command, out var reason), command);
        Assert.NotEqual(string.Empty, reason);
    }

    [Theory]
    [InlineData("python3 -c print(1)")]
    [InlineData("python3 -c x")]
    [InlineData("python3 -m pip install requests")]
    [InlineData("python3 -m http.server")]
    [InlineData("python3 -m")]
    [InlineData("python3 -i calc.py")]
    [InlineData("pip install requests")]
    [InlineData("node calc.js")]
    [InlineData("python3 /tmp/x.py")]
    public void Python_DeniesEverythingElse(string command)
        => Assert.False(Python.IsAllowed(command, out _), command);

    /// <summary>Running a file the agent wrote is running the agent's code: denied unless explicitly enabled.</summary>
    [Theory]
    [InlineData("node todo.js")]
    [InlineData("node report.test.js")]
    [InlineData("node --test")]
    [InlineData("node --check --test")]
    [InlineData("node src/main.js 1 2")]
    public void Node_WithoutAgentCodePermission_DeniesEveryCommandThatExecutesAFile(string command)
    {
        Assert.False(NodeNoCode.IsAllowed(command, out var reason), command);
        Assert.Equal(BenchmarkApprovalPolicy.AgentCodeNotEnabledReason, reason);
        Assert.True(Node.IsAllowed(command, out _));
    }

    [Theory]
    [InlineData("python3 calc.py")]
    [InlineData("python3 -B calc.py 2+3")]
    [InlineData("python3 -m unittest")]
    [InlineData("python3 -m unittest tests/test_calc.py")]
    [InlineData("python3 -m py_compile -B calc.py")]
    public void Python_WithoutAgentCodePermission_DeniesEveryCommandThatExecutesAFile(string command)
    {
        Assert.False(PythonNoCode.IsAllowed(command, out var reason), command);
        Assert.Equal(BenchmarkApprovalPolicy.AgentCodeNotEnabledReason, reason);
    }

    /// <summary>Syntax checks only parse the file; nothing the agent wrote is executed.</summary>
    [Theory]
    [InlineData("node --check blocks.js", true)]
    [InlineData("node --check \"blocks.js\"", true)]
    [InlineData("python -m py_compile \"inventory.py\"", false)]
    [InlineData("python3 -B -m py_compile calc.py", false)]
    public void SyntaxChecks_NeedNoAgentCodePermission(string command, bool node)
        => Assert.True((node ? NodeNoCode : PythonNoCode).IsAllowed(command, out _), command);

    [Fact]
    public void TryParse_ReturnsTheExactArgumentArrayThatWasChecked()
    {
        Assert.True(Node.TryParse("node  --check   \"blocks.js\"", out var arguments, out _));
        Assert.Equal(new[] { "node", "--check", "blocks.js" }, arguments);

        Assert.False(Node.TryParse("node x.js; rm -rf y", out var none, out _));
        Assert.Empty(none);
    }

    [Fact]
    public void UnknownToolchain_AllowsNothing()
    {
        var policy = BenchmarkApprovalPolicy.ForToolchain("cobol", allowAgentCode: true);
        Assert.Empty(policy.AllowedPrograms);
        Assert.False(policy.IsAllowed("node x.js", out _));
    }

    [Fact]
    public async Task Responder_ApprovesOnceOrRejects_ThroughTheApplicationsApprovalGate_AndCounts()
    {
        var approvals = new TerminalApprovalService(new NoTerminal());
        var responder = new ApprovalResponder(approvals, Node);

        using (responder.Attach("session-1"))
        {
            Assert.Equal(TerminalApprovalDecision.ApproveOnce,
                await approvals.RequestApprovalAsync("session-1", "/ws", "node todo.js", "test"));
            Assert.Equal(TerminalApprovalDecision.Reject,
                await approvals.RequestApprovalAsync("session-1", "/ws", "npm install", "test"));
            Assert.Equal(TerminalApprovalDecision.Reject,
                await approvals.RequestApprovalAsync("session-1", "/ws", "node -e x", "test"));
        }

        Assert.Equal(3, responder.Requested);
        Assert.Equal(1, responder.Approved);
        Assert.Equal(2, responder.Denied);
        Assert.Equal(new[] { "npm install", "node -e x" }, responder.DeniedCommands);

        // Without a responder attached the application rejects on its own: nothing is approved by default.
        Assert.Equal(TerminalApprovalDecision.Reject,
            await approvals.RequestApprovalAsync("session-1", "/ws", "node todo.js", "test"));
    }

    [Fact]
    public void BenchmarkSettings_KeepTheApplicationsApprovalGateOn()
    {
        // The settings the benchmark saves: policy "ask", no user allowlist. Mutating commands then always ask.
        var settings = new AppSettings
        {
            TerminalApprovalPolicy = "ask",
            RequireApprovalForMutatingCommands = true,
            CommandAllowlist = new List<string>()
        };
        var approvals = new TerminalApprovalService(new NoTerminal());

        Assert.True(approvals.RequiresApproval("node todo.js", settings));
        Assert.True(approvals.RequiresApproval("npm install", settings));
        Assert.True(approvals.RequiresApproval("rm -rf x", settings));
    }

    /// <summary>A terminal service that knows no read-only or build commands and runs nothing.</summary>
    private sealed class NoTerminal : ITerminalService
    {
        public bool IsReadOnlyCommand(string commandLine) => false;
        public bool IsSafeBuildOrCheckCommand(string commandLine) => false;
        public bool IsLongRunningDevServerCommand(string commandLine) => false;
        public bool IsDeniedCommand(string commandLine, AppSettings settings) => false;

        public Task<TerminalCommandResult> RunCommandAsync(
            string workspaceRoot, string commandLine, int timeoutSeconds = 60, CancellationToken ct = default) =>
            throw new InvalidOperationException("no command may run in this test");
    }
}
