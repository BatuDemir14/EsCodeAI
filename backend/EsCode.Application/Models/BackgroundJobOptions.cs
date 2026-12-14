namespace EsCode.Application.Models;

/// <summary>Host-level knobs of background jobs; the user-facing limits live in <c>AppSettings</c>.</summary>
public sealed class BackgroundJobOptions
{
    /// <summary>Replaces <c>AppSettings.BackgroundJobApprovalTimeoutSeconds</c> (tests use a short one).</summary>
    public TimeSpan? ApprovalTimeoutOverride { get; init; }

    /// <summary>Replaces <c>AppSettings.BackgroundJobMaxMinutes</c>.</summary>
    public TimeSpan? WallClockLimitOverride { get; init; }

    /// <summary>Most log lines kept per job.</summary>
    public int MaxLogLines { get; init; } = 300;
}
