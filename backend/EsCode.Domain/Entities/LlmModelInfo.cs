using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class LlmModelInfo
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    /// <summary>Total tokens (input + output) the model accepts; 32768 is the conservative default for unknown models.</summary>
    public int ContextWindow { get; set; } = 32768;
    public int MaxOutputTokens { get; set; } = 4096;

    /// <summary>
    /// True once the user edited <see cref="ContextWindow"/> or <see cref="MaxOutputTokens"/> in Model Studio;
    /// documented limits of known models then never overwrite them.
    /// </summary>
    public bool LimitsUserSet { get; set; }

    /// <summary>
    /// Set when the provider answered a call for this model with 404 "model not found / not available"; Model
    /// Studio shows it, and a turn that names it uses the provider's default model instead. Cleared by the user.
    /// </summary>
    public bool IsUnavailable { get; set; }

    /// <summary>Provider text of the 404 that marked the model unavailable (truncated).</summary>
    public string? UnavailableReason { get; set; }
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
