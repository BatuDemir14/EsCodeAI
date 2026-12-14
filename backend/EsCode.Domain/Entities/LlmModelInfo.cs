using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class LlmModelInfo
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public int ContextWindow { get; set; } = 32768;
    public int MaxOutputTokens { get; set; } = 4096;
    public double DefaultTemperature { get; set; } = 0.2;
    public bool SupportsTools { get; set; } = true;
    public bool SupportsStreaming { get; set; } = true;
    public bool SupportsVision { get; set; }

    /// <summary>USD per million uncached input tokens; null when the price is unknown.</summary>
    public decimal? InputPricePerMTok { get; set; }

    /// <summary>USD per million output tokens; null when the price is unknown.</summary>
    public decimal? OutputPricePerMTok { get; set; }

    /// <summary>USD per million input tokens read from the provider's prompt cache; null bills them as plain input.</summary>
    public decimal? CachedInputPricePerMTok { get; set; }

    /// <summary>USD per million input tokens written to the prompt cache; null bills them as plain input.</summary>
    public decimal? CacheWriteInputPricePerMTok { get; set; }
}
