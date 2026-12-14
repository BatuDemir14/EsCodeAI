using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// The per-turn loop limits, read once from <see cref="AppSettings"/> and clamped to sane ranges so a
/// broken or hand-edited setting can neither disable the protection nor make a turn impossible.
/// </summary>
public sealed record TurnLimits(
    int MaxModelRounds,
    int MaxToolCalls,
    int MaxRepeatedToolCalls,
    int MaxNoProgressRounds,
    int MaxDeniedToolCalls)
{
    public const int DefaultMaxModelRounds = 120;
    public const int DefaultMaxToolCalls = 300;
    public const int DefaultMaxRepeatedToolCalls = 3;
    public const int DefaultMaxNoProgressRounds = 5;
    public const int DefaultMaxDeniedToolCalls = 8;

    public static TurnLimits Default { get; } = new(
        DefaultMaxModelRounds,
        DefaultMaxToolCalls,
        DefaultMaxRepeatedToolCalls,
        DefaultMaxNoProgressRounds,
        DefaultMaxDeniedToolCalls);

    public static TurnLimits FromSettings(AppSettings settings) => new(
        Math.Clamp(settings.MaxModelRoundsPerTurn, 1, 500),
        Math.Clamp(settings.MaxToolCallsPerTurn, 1, 5000),
        Math.Clamp(settings.MaxRepeatedToolCalls, 2, 20),
        Math.Clamp(settings.MaxNoProgressRounds, 2, 50),
        Math.Clamp(settings.MaxDeniedToolCalls, 1, 100));
}
