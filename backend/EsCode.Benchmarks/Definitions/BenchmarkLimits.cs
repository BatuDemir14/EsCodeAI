namespace EsCode.Benchmarks.Definitions;

/// <summary>Per-task caps. Reaching one ends the task with a recorded "cap hit" outcome; it is never an error.</summary>
public sealed record BenchmarkLimits
{
    public int WallTimeSeconds { get; init; } = 300;

    /// <summary>Chat turns (the task prompt plus follow-up prompts) the runner may send.</summary>
    public int MaxTurns { get; init; } = 1;

    /// <summary>Model requests across all turns of the task.</summary>
    public int MaxModelRoundTrips { get; init; } = 25;

    public int MaxToolCalls { get; init; } = 40;

    /// <summary>Prompt plus completion tokens across all model requests of the task.</summary>
    public int MaxTokens { get; init; } = 250_000;

    /// <summary>Values of <paramref name="overrides"/> that are set (greater than zero) replace the ones here.</summary>
    public BenchmarkLimits With(BenchmarkLimitOverrides? overrides) => overrides is null
        ? this
        : new BenchmarkLimits
        {
            WallTimeSeconds = overrides.WallTimeSeconds is > 0 ? overrides.WallTimeSeconds.Value : WallTimeSeconds,
            MaxTurns = overrides.MaxTurns is > 0 ? overrides.MaxTurns.Value : MaxTurns,
            MaxModelRoundTrips = overrides.MaxModelRoundTrips is > 0 ? overrides.MaxModelRoundTrips.Value : MaxModelRoundTrips,
            MaxToolCalls = overrides.MaxToolCalls is > 0 ? overrides.MaxToolCalls.Value : MaxToolCalls,
            MaxTokens = overrides.MaxTokens is > 0 ? overrides.MaxTokens.Value : MaxTokens
        };
}
