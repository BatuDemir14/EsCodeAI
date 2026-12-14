using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.Pricing;

/// <summary>Turns token usage into an estimated USD cost. Returns null instead of guessing when no price is known.</summary>
public static class UsageCostCalculator
{
    private const decimal TokensPerMTok = 1_000_000m;

    /// <summary>
    /// The price to use for a model: the one entered in Model Studio when both input and output prices are set,
    /// otherwise the built-in list price for Anthropic providers, otherwise null (price unknown).
    /// </summary>
    public static ModelPricing? ResolvePricing(LlmProviderConfig provider, string modelId)
    {
        var model = provider.Models.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
        if (model is { InputPricePerMTok: { } input, OutputPricePerMTok: { } output } && input >= 0 && output >= 0)
        {
            return new ModelPricing(input, output, model.CachedInputPricePerMTok, model.CacheWriteInputPricePerMTok);
        }

        return provider.Kind == LlmProviderKind.Anthropic ? KnownModelPrices.FindAnthropic(modelId) : null;
    }

    /// <param name="promptTokens">All input tokens, including the cached ones.</param>
    /// <param name="cacheReadTokens">Part of <paramref name="promptTokens"/> read from the prompt cache.</param>
    /// <param name="cacheCreationTokens">Part of <paramref name="promptTokens"/> written to the prompt cache.</param>
    public static decimal? Calculate(
        ModelPricing? pricing,
        int promptTokens,
        int completionTokens,
        int cacheReadTokens = 0,
        int cacheCreationTokens = 0)
    {
        if (pricing is null) return null;

        int cacheRead = Math.Clamp(cacheReadTokens, 0, Math.Max(0, promptTokens));
        int cacheWrite = Math.Clamp(cacheCreationTokens, 0, Math.Max(0, promptTokens) - cacheRead);
        int plainInput = Math.Max(0, promptTokens) - cacheRead - cacheWrite;

        decimal cost =
            plainInput * pricing.InputPerMTok +
            cacheRead * (pricing.CachedInputPerMTok ?? pricing.InputPerMTok) +
            cacheWrite * (pricing.CacheWriteInputPerMTok ?? pricing.InputPerMTok) +
            Math.Max(0, completionTokens) * pricing.OutputPerMTok;

        return decimal.Round(cost / TokensPerMTok, 6);
    }
}
