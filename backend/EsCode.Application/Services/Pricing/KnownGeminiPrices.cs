using EsCode.Application.Models;

namespace EsCode.Application.Services.Pricing;

/// <summary>
/// Built-in Gemini API list prices (paid "Standard" tier), used only when a model has no price of its own in
/// Model Studio and the provider is not marked as free tier.
///
/// SOURCE : https://aistudio.google.com/docs/pricing (https://ai.google.dev/gemini-api/docs/pricing redirects
///          there), "Standard" tab of each model, "Paid Tier, per 1M tokens in USD"
/// READ ON: 2026-12-14
/// UNIT   : USD per million tokens: input (text), output (including thinking tokens), context caching.
///
/// Only text input prices are used (audio input costs more on some models). Context-cache storage (per hour)
/// is not modelled and cache writes are billed as plain input. Gemini 3.1 Pro Preview is listed with its
/// prompts-up-to-200k prices; longer prompts cost more and are not modelled. Aliases such as
/// gemini-flash-latest and models without a price row on the page (e.g. gemini-3.5-flash) have no built-in
/// price. Rows with a start date apply from that day (UTC); the page announces increases for 2027-01-01.
/// </summary>
public static class KnownGeminiPrices
{
    public const string Source = "https://aistudio.google.com/docs/pricing";
    public const string RetrievedOn = "2026-12-14";

    private static readonly DateOnly Always = DateOnly.MinValue;
    private static readonly DateOnly From2027 = new(2027, 1, 1);

    // Model id -> (first day the price applies, prices). Later rows of the same id replace earlier ones.
    private static readonly (string Id, DateOnly From, ModelPricing Pricing)[] Rows =
    [
        ("gemini-4-carbon", Always, new(4.00m, 20.00m, 0.20m)),
        ("gemini-4-neon", Always, new(3.00m, 15.00m, 0.15m)),
        ("gemini-4-hydrogen", Always, new(1.50m, 7.50m, 0.075m)),
        ("gemini-3.8-flash", Always, new(0.75m, 3.75m, 0.075m)),
        ("gemini-3.8-flash", From2027, new(1.50m, 7.50m, 0.15m)),
        ("gemini-3.6-flash", Always, new(0.75m, 3.75m, 0.075m)),
        ("gemini-3.6-flash", From2027, new(1.50m, 7.50m, 0.15m)),
        ("gemini-3.5-flash-lite", Always, new(0.30m, 2.50m, 0.03m)),
        ("gemini-3.1-flash-lite", Always, new(0.25m, 1.50m, 0.025m)),
        ("gemini-3.1-pro-preview", Always, new(2.00m, 12.00m, 0.20m)),
        ("gemini-3-flash-preview", Always, new(0.50m, 3.00m, 0.05m)),
        ("gemini-2.5-flash-lite", Always, new(0.10m, 0.40m, 0.01m))
    ];

    /// <summary>The list price of a Gemini model id on a given day, or null when the id has no row.</summary>
    public static ModelPricing? Find(string? modelId, DateOnly on)
    {
        var id = (modelId ?? string.Empty).Trim();
        if (id.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) id = id["models/".Length..];
        if (id.Length == 0) return null;

        ModelPricing? found = null;
        foreach (var (rowId, from, pricing) in Rows)
        {
            if (string.Equals(rowId, id, StringComparison.OrdinalIgnoreCase) && from <= on)
            {
                found = pricing;
            }
        }
        return found;
    }

    /// <summary>True for Google's OpenAI-compatible Gemini endpoint.</summary>
    public static bool IsGeminiEndpoint(string? baseUrl) =>
        (baseUrl ?? string.Empty).Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase);
}
