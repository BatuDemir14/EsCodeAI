using EsCode.Application.Models;

namespace EsCode.Application.Services.Pricing;

/// <summary>
/// Built-in list prices, used only when a model has no price of its own in Model Studio.
///
/// SOURCE : https://platform.claude.com/docs/en/about-claude/pricing ("Model pricing" table)
/// READ ON: 2026-12-14
/// UNIT   : USD per million tokens (input, output, cache read, 5-minute cache write).
///
/// Prices change. To update, edit the rows below and the date above; nothing else depends on the numbers.
/// These are list prices of the first-party API: batch, fast mode, data-residency and long-context
/// surcharges, other platforms and negotiated discounts are not modelled, so every cost derived from this
/// table is an estimate. A model that is not listed has no known price and gets no cost at all.
/// </summary>
public static class KnownModelPrices
{
    public const string Source = "https://platform.claude.com/docs/en/about-claude/pricing";
    public const string RetrievedOn = "2026-12-14";

    // Model id prefix -> prices. An id matches a row when it equals the prefix or continues with a
    // "-YYYYMMDD" snapshot date or "-latest".
    private static readonly (string IdPrefix, ModelPricing Pricing)[] Anthropic =
    [
        ("claude-fable-5-2", new(8m, 40m, 0.20m, 10m)),
        ("claude-mythos-5-2", new(8m, 40m, 0.20m, 10m)),
        ("claude-fable-5-1", new(10m, 50m, 0.25m, 12.50m)),
        ("claude-mythos-5-1", new(10m, 50m, 0.25m, 12.50m)),
        ("claude-fable-5", new(10m, 50m, 1m, 12.50m)),
        ("claude-mythos-5", new(10m, 50m, 1m, 12.50m)),
        ("claude-opus-5-5", new(4m, 20m, 0.20m, 5m)),
        ("claude-opus-5", new(5m, 25m, 0.50m, 6.25m)),
        ("claude-opus-4-8", new(5m, 25m, 0.50m, 6.25m)),
        ("claude-opus-4-7", new(5m, 25m, 0.50m, 6.25m)),
        ("claude-opus-4-6", new(5m, 25m, 0.50m, 6.25m)),
        ("claude-opus-4-5", new(5m, 25m, 0.50m, 6.25m)),
        ("claude-opus-4-1", new(15m, 75m, 1.50m, 18.75m)),
        ("claude-opus-4", new(15m, 75m, 1.50m, 18.75m)),
        ("claude-sonnet-5-5", new(2m, 10m, 0.10m, 2.50m)),
        ("claude-sonnet-5", new(2m, 10m, 0.20m, 2.50m)),
        ("claude-sonnet-4-6", new(3m, 15m, 0.30m, 3.75m)),
        ("claude-sonnet-4-5", new(3m, 15m, 0.30m, 3.75m)),
        ("claude-sonnet-4", new(3m, 15m, 0.30m, 3.75m)),
        // Claude Haiku 5.5: prices for prompts up to 100,000 tokens; larger prompts cost 5x and are not modelled.
        ("claude-haiku-5-5", new(0.10m, 0.50m, 0.01m, 0.125m)),
        ("claude-haiku-4-5", new(1m, 5m, 0.10m, 1.25m))
    ];

    /// <summary>The list price of an Anthropic model id, or null when the id is not in the table.</summary>
    public static ModelPricing? FindAnthropic(string? modelId)
    {
        var id = (modelId ?? string.Empty).Trim();
        if (id.Length == 0) return null;

        foreach (var (prefix, pricing) in Anthropic)
        {
            if (!id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = id[prefix.Length..];
            if (rest.Length == 0 || rest.Equals("-latest", StringComparison.OrdinalIgnoreCase) || IsSnapshotDate(rest))
            {
                return pricing;
            }
        }

        return null;
    }

    private static bool IsSnapshotDate(string suffix) =>
        suffix.Length == 9 && suffix[0] == '-' && suffix.Skip(1).All(char.IsAsciiDigit);
}
