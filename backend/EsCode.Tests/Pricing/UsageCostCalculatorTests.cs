using EsCode.Application.Models;
using EsCode.Application.Services.Pricing;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Pricing;

public sealed class UsageCostCalculatorTests
{
    private static LlmProviderConfig Provider(LlmProviderKind kind, params LlmModelInfo[] models) =>
        new() { Id = "p", Kind = kind, Models = models.ToList() };

    [Fact]
    public void WithoutCache_CostIsInputPlusOutput()
    {
        var pricing = new ModelPricing(InputPerMTok: 3m, OutputPerMTok: 15m);

        // 1,000,000 input * $3 + 200,000 output * $15 = $3 + $3
        Assert.Equal(6.00m, UsageCostCalculator.Calculate(pricing, 1_000_000, 200_000));
        Assert.Equal(0.0045m, UsageCostCalculator.Calculate(pricing, 1_000, 100));
    }

    [Fact]
    public void WithCache_ReadAndWriteTokensAreBilledAtTheirOwnPrices()
    {
        var pricing = new ModelPricing(3m, 15m, CachedInputPerMTok: 0.30m, CacheWriteInputPerMTok: 3.75m);

        // prompt 10,000 = 2,000 plain + 7,000 cache read + 1,000 cache write; 500 output
        // 2,000*3 + 7,000*0.30 + 1,000*3.75 + 500*15 = 6,000 + 2,100 + 3,750 + 7,500 = 19,350 / 1e6
        var cost = UsageCostCalculator.Calculate(pricing, 10_000, 500, cacheReadTokens: 7_000, cacheCreationTokens: 1_000);

        Assert.Equal(0.01935m, cost);
        Assert.True(cost < UsageCostCalculator.Calculate(pricing, 10_000, 500), "cache reads must make the turn cheaper");
    }

    [Fact]
    public void WithCache_ButNoCachePrices_CachedTokensAreBilledAsPlainInput()
    {
        var pricing = new ModelPricing(2m, 10m);

        Assert.Equal(
            UsageCostCalculator.Calculate(pricing, 10_000, 500),
            UsageCostCalculator.Calculate(pricing, 10_000, 500, cacheReadTokens: 7_000, cacheCreationTokens: 1_000));
    }

    [Fact]
    public void CacheCounts_LargerThanThePrompt_AreClamped_NeverNegative()
    {
        var pricing = new ModelPricing(1m, 1m, 0.1m, 2m);

        Assert.Equal(0.0001m, UsageCostCalculator.Calculate(pricing, 1_000, 0, cacheReadTokens: 5_000, cacheCreationTokens: 5_000));
        Assert.Equal(0m, UsageCostCalculator.Calculate(pricing, -5, -5));
    }

    [Fact]
    public void UnknownPrice_GivesNoCost_InsteadOfAGuess()
    {
        Assert.Null(UsageCostCalculator.Calculate(null, 1_000_000, 1_000_000));

        // A local / OpenAI-compatible model nobody priced, and an Anthropic id that is not in the table.
        Assert.Null(UsageCostCalculator.ResolvePricing(Provider(LlmProviderKind.OpenAiCompatible, new LlmModelInfo { Id = "qwen-local" }), "qwen-local"));
        Assert.Null(UsageCostCalculator.ResolvePricing(Provider(LlmProviderKind.OpenAiCompatible), "claude-sonnet-4-6"));
        Assert.Null(UsageCostCalculator.ResolvePricing(Provider(LlmProviderKind.Anthropic), "claude-3-5-haiku-latest"));
        Assert.Null(UsageCostCalculator.ResolvePricing(Provider(LlmProviderKind.Anthropic), "claude-opus-4-9"));

        // Only one of the two required prices entered: still unknown.
        var half = new LlmModelInfo { Id = "m", InputPricePerMTok = 1m };
        Assert.Null(UsageCostCalculator.ResolvePricing(Provider(LlmProviderKind.OpenAiCompatible, half), "m"));
    }

    [Fact]
    public void PriceEnteredInModelStudio_WinsOverTheBuiltInTable()
    {
        var custom = new LlmModelInfo
        {
            Id = "claude-sonnet-4-6",
            InputPricePerMTok = 1m,
            OutputPricePerMTok = 2m,
            CachedInputPricePerMTok = 0.5m
        };

        var pricing = UsageCostCalculator.ResolvePricing(Provider(LlmProviderKind.Anthropic, custom), "CLAUDE-SONNET-4-6");

        Assert.Equal(new ModelPricing(1m, 2m, 0.5m, null), pricing);
    }

    [Theory]
    [InlineData("claude-sonnet-4-6", 3, 15, 0.30, 3.75)]
    [InlineData("claude-opus-4-5-20251101", 5, 25, 0.50, 6.25)]
    [InlineData("claude-opus-5-5", 4, 20, 0.20, 5)]
    [InlineData("claude-opus-5", 5, 25, 0.50, 6.25)]
    [InlineData("claude-fable-5-2", 8, 40, 0.20, 10)]
    [InlineData("claude-haiku-4-5", 1, 5, 0.10, 1.25)]
    public void BuiltInTable_MatchesThePublishedListPrice(string modelId, double input, double output, double cacheRead, double cacheWrite)
    {
        var pricing = UsageCostCalculator.ResolvePricing(Provider(LlmProviderKind.Anthropic), modelId);

        Assert.Equal(new ModelPricing((decimal)input, (decimal)output, (decimal)cacheRead, (decimal)cacheWrite), pricing);
    }

    [Fact]
    public void BuiltInTable_RecordsItsSourceAndDate()
    {
        Assert.StartsWith("https://", KnownModelPrices.Source);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", KnownModelPrices.RetrievedOn);
    }
}
