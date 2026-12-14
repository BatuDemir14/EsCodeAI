using EsCode.Application.Interfaces;
using EsCode.Benchmarks.Verification;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;
using EsCode.Infrastructure.Terminal;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// The terminal of a benchmark run. The application's analysis of what is read-only, a build check or denied
/// is kept as it is; only how a command is started changes:
/// <list type="bullet">
/// <item>a command the <see cref="BenchmarkApprovalPolicy"/> approves is started as the argument array the
/// policy checked, without a shell;</item>
/// <item>one of the application's read-only inspection commands (<c>ls</c>, <c>cat</c>, <c>git status</c> ...)
/// is started in the platform shell, as the application does;</item>
/// <item>anything else is not started at all, whatever let it get this far.</item>
/// </list>
/// Every process gets the scrubbed environment (no keys or tokens, HOME and temp inside the sandbox), a
/// timeout and a process-tree kill. This limits what a command inherits; it is not a sandbox: a started
/// process still has the user's file and network access.
/// </summary>
public sealed class BenchmarkTerminalService : ITerminalService
{
    public const int RefusedExitCode = 126;

    private readonly ITerminalService _inner;
    private readonly BenchmarkApprovalPolicy _policy;
    private readonly BenchmarkSandbox _sandbox;

    public BenchmarkTerminalService(ITerminalService inner, BenchmarkApprovalPolicy policy, BenchmarkSandbox sandbox)
    {
        _inner = inner;
        _policy = policy;
        _sandbox = sandbox;
    }

    public bool IsReadOnlyCommand(string commandLine) => _inner.IsReadOnlyCommand(commandLine);

    public bool IsSafeBuildOrCheckCommand(string commandLine) => _inner.IsSafeBuildOrCheckCommand(commandLine);

    public bool IsLongRunningDevServerCommand(string commandLine) => _inner.IsLongRunningDevServerCommand(commandLine);

    public bool IsDeniedCommand(string commandLine, AppSettings settings) => _inner.IsDeniedCommand(commandLine, settings);

    public async Task<TerminalCommandResult> RunCommandAsync(
        string workspaceRoot,
        string commandLine,
        int timeoutSeconds = 60,
        CancellationToken ct = default)
    {
        var directory = Path.GetFullPath(string.IsNullOrWhiteSpace(workspaceRoot) ? _sandbox.Workspace : workspaceRoot);
        if (!IsolationGuard.IsSameOrInside(directory, _sandbox.Workspace) || !Directory.Exists(directory))
        {
            return Refused("the working directory is not the task workspace");
        }

        var timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 2, 300));
        ProcessOutcome outcome;
        if (_policy.TryParse(commandLine, out var arguments, out var reason))
        {
            outcome = await ScrubbedProcess.RunAsync(
                arguments[0], arguments.Skip(1).ToList(), directory, _sandbox.ScratchDirectory, timeout, ct);
        }
        else if (_inner.IsReadOnlyCommand(commandLine))
        {
            outcome = await ScrubbedProcess.RunAsync(
                PlatformShell.CreateStartInfo(commandLine, directory), _sandbox.ScratchDirectory, timeout, ct);
        }
        else
        {
            return Refused(reason);
        }

        return new TerminalCommandResult
        {
            ExitCode = outcome.Started ? outcome.ExitCode : 127,
            StdOut = outcome.StdOut,
            StdErr = outcome.StdErr,
            DurationMs = outcome.DurationMs,
            TimedOut = outcome.TimedOut
        };
    }

    private static TerminalCommandResult Refused(string reason) => new()
    {
        ExitCode = RefusedExitCode,
        StdOut = string.Empty,
        StdErr = $"Benchmark policy: the command was not started ({reason}).",
        DurationMs = 0,
        TimedOut = false
    };
}
