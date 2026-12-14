namespace EsCode.Benchmarks.Reporting;

/// <param name="Prompt">All input tokens, cached ones included.</param>
/// <param name="CacheRead">Part of <paramref name="Prompt"/> read from the provider's prompt cache.</param>
/// <param name="CacheCreation">Part of <paramref name="Prompt"/> written to the prompt cache.</param>
public sealed record TokenUsage(long Prompt, long Completion, long CacheRead, long CacheCreation)
{
    public static TokenUsage Zero { get; } = new(0, 0, 0, 0);

    [System.Text.Json.Serialization.JsonIgnore]
    public long Total => Prompt + Completion;
}
