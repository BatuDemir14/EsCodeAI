namespace EsCode.Benchmarks.Verification;

/// <summary>Result of a child process started by the runner.</summary>
/// <param name="Started">False when the executable could not be started (not installed, not on PATH).</param>
public sealed record ProcessOutcome(bool Started, int ExitCode, string StdOut, string StdErr, bool TimedOut, long DurationMs)
{
    public bool Succeeded => Started && !TimedOut && ExitCode == 0;
}
