namespace EsCode.Benchmarks.Live;

/// <summary>
/// The provider of a live run, from a config file or from <c>ESCODE_BENCH_*</c> environment variables. It
/// never contains the key itself, only the NAME of the environment variable that holds it.
/// </summary>
public sealed record LiveProviderConfig
{
    /// <summary><c>openai</c> (any OpenAI-compatible endpoint, also local ones) or <c>anthropic</c>.</summary>
    public string ProviderType { get; init; } = string.Empty;

    public string BaseUrl { get; init; } = string.Empty;

    public string ModelId { get; init; } = string.Empty;

    /// <summary>Name of the environment variable that holds the API key; optional for a loopback endpoint.</summary>
    public string? ApiKeyEnv { get; init; }

    /// <summary>USD per million input tokens; with <see cref="OutputPricePerMTok"/> it enables the cost estimate.</summary>
    public decimal? InputPricePerMTok { get; init; }

    public decimal? OutputPricePerMTok { get; init; }

    public decimal? CachedInputPricePerMTok { get; init; }

    public decimal? CacheWriteInputPricePerMTok { get; init; }

    public int? ContextWindow { get; init; }

    public int? MaxOutputTokens { get; init; }
}
