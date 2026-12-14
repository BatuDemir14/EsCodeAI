namespace EsCode.Benchmarks.Definitions;

/// <summary>Limits a scripted scenario tightens for itself (for example a low round-trip cap for a looping script).</summary>
public sealed record BenchmarkLimitOverrides
{
    public int? WallTimeSeconds { get; init; }
    public int? MaxTurns { get; init; }
    public int? MaxModelRoundTrips { get; init; }
    public int? MaxToolCalls { get; init; }
    public int? MaxTokens { get; init; }
}
