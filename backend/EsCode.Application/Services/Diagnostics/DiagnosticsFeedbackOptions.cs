namespace EsCode.Application.Services.Diagnostics;

/// <summary>Limits of the diagnostics added to a file-writing tool's result.</summary>
public sealed class DiagnosticsFeedbackOptions
{
    /// <summary>Longest a tool call waits for diagnostics, server start-up included (issue #17: 3 seconds).</summary>
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// After the first answer, how long to wait for a follow-up publish of the same files (some servers publish
    /// syntax errors first and semantic errors a moment later). Bounded by <see cref="MaxWait"/>.
    /// </summary>
    public TimeSpan SettleTime { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>At most this many error lines in a tool result.</summary>
    public int MaxEntries { get; init; } = 20;

    /// <summary>At most this many changed files are synced per tool call.</summary>
    public int MaxFiles { get; init; } = 15;
}
