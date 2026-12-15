using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.Pricing;

/// <summary>Turns token usage into an estimated USD cost. Returns null instead of guessing when no price is known.</summary>
public static class UsageCostCalculator
{
    private const decimal TokensPerMTok = 1_000_000m;

    /// <summary>A free-tier provider costs nothing (unless a model has its own price in Model Studio).</summary>
    public static readonly ModelPricing FreeTier = new(0m, 0m, 0m, 0m);

    /// <summary>
    /// The price to use for a model: the one entered in Model Studio when both input and output prices are set,
    /// otherwise zero for a provider marked as free tier, otherwise the built-in list price (Anthropic, Gemini),
    /// otherwise null (price unknown).
    /// </summary>
    public static ModelPricing? ResolvePricing(LlmProviderConfig provider, string modelId) =>
        ResolvePricing(provider, modelId, DateOnly.FromDateTime(DateTime.UtcNow));

    /// <param name="on">Day whose list price applies (some Gemini prices change on a set date).</param>
    public static ModelPricing? ResolvePricing(LlmProviderConfig provider, string modelId, DateOnly on)
    {
        var model = provider.Models.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
        if (model is { InputPricePerMTok: { } input, OutputPricePerMTok: { } output } && input >= 0 && output >= 0)
        {
            return new ModelPricing(input, output, model.CachedInputPricePerMTok, model.CacheWriteInputPricePerMTok);
        }

        if (provider.IsFreeTier) return FreeTier;
        if (provider.Kind == LlmProviderKind.Anthropic) return KnownModelPrices.FindAnthropic(modelId);
        return KnownGeminiPrices.IsGeminiEndpoint(provider.BaseUrl) ? KnownGeminiPrices.Find(modelId, on) : null;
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
