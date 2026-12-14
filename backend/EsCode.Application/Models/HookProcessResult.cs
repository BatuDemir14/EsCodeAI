namespace EsCode.Application.Models;

/// <summary>How a hook process ended. Output is capped by the runner.</summary>
/// <param name="StartError">Why the process could not be started; null when it started.</param>
public sealed record HookProcessResult(
    int? ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut,
    long DurationMs,
    string? StartError = null);
