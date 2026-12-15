using EsCode.Application.Models;
using EsCode.Application.Services.Pricing;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Pricing;

/// <summary>Gemini list prices from the official pricing page, the free-tier switch and the precedence.</summary>
public sealed class KnownGeminiPricesTests
{
    private const string GeminiBaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai";
    private static readonly DateOnly Today = new(2026, 12, 14);

    private static LlmProviderConfig Gemini(bool freeTier = false, params LlmModelInfo[] models) => new()
    {
        Id = "gemini",
        Kind = LlmProviderKind.OpenAiCompatible,
        BaseUrl = GeminiBaseUrl,
        IsFreeTier = freeTier,
        Models = models.ToList()
    };

    [Theory]
    [InlineData("gemini-3.5-flash-lite", 0.30, 2.50, 0.03)]
    [InlineData("models/gemini-3.5-flash-lite", 0.30, 2.50, 0.03)]
    [InlineData("gemini-3.6-flash", 0.75, 3.75, 0.075)]
    [InlineData("gemini-3.8-flash", 0.75, 3.75, 0.075)]
    [InlineData("gemini-4-carbon", 4.00, 20.00, 0.20)]
    [InlineData("gemini-4-hydrogen", 1.50, 7.50, 0.075)]
    [InlineData("gemini-3.1-pro-preview", 2.00, 12.00, 0.20)]
    [InlineData("gemini-2.5-flash-lite", 0.10, 0.40, 0.01)]
    public void Find_ReturnsTheListPrice(string modelId, double input, double output, double cached)
    {
        var price = KnownGeminiPrices.Find(modelId, Today);

        Assert.Equal(new ModelPricing((decimal)input, (decimal)output, (decimal)cached), price);
    }

    [Fact]
    public void DatedPrices_SwitchOnTheAnnouncedDay()
    {
        Assert.Equal(0.75m, KnownGeminiPrices.Find("gemini-3.6-flash", new DateOnly(2026, 12, 31))!.InputPerMTok);
        Assert.Equal(new ModelPricing(1.50m, 7.50m, 0.15m), KnownGeminiPrices.Find("gemini-3.6-flash", new DateOnly(2027, 1, 1)));
    }

    [Theory]
    [InlineData("gemini-3.5-flash")] // no price row on the page
    [InlineData("gemini-flash-latest")] // alias: its target is not stated
    [InlineData("gemini-3.8-flash-tts")]
    [InlineData("")]
    public void Find_HasNoPriceForUnlistedIds(string modelId)
    {
        Assert.Null(KnownGeminiPrices.Find(modelId, Today));
    }

    [Fact]
    public void ResolvePricing_Precedence_ModelStudioPrice_ThenFreeTier_ThenListPrice()
    {
        var own = new LlmModelInfo { Id = "gemini-3.6-flash", InputPricePerMTok = 9m, OutputPricePerMTok = 9m };

        Assert.Equal(9m, UsageCostCalculator.ResolvePricing(Gemini(true, own), "gemini-3.6-flash", Today)!.InputPerMTok);
        Assert.Equal(UsageCostCalculator.FreeTier, UsageCostCalculator.ResolvePricing(Gemini(true), "gemini-3.6-flash", Today));
        Assert.Equal(UsageCostCalculator.FreeTier, UsageCostCalculator.ResolvePricing(Gemini(true), "gemini-flash-latest", Today));
        Assert.Equal(0.75m, UsageCostCalculator.ResolvePricing(Gemini(), "gemini-3.6-flash", Today)!.InputPerMTok);
        Assert.Null(UsageCostCalculator.ResolvePricing(Gemini(), "gemini-flash-latest", Today));
    }

    [Fact]
    public void ListPrices_ApplyOnlyToTheGeminiEndpoint()
    {
        var other = new LlmProviderConfig { Kind = LlmProviderKind.OpenAiCompatible, BaseUrl = "https://openrouter.ai/api/v1" };

        Assert.Null(UsageCostCalculator.ResolvePricing(other, "gemini-3.6-flash", Today));
    }

    [Fact]
    public void FreeTierCost_IsZero()
    {
        Assert.Equal(0m, UsageCostCalculator.Calculate(UsageCostCalculator.FreeTier, 1_000_000, 50_000, cacheReadTokens: 1000));
    }

    [Fact]
    public void ACostIsComputedFromTheListPrice()
    {
        // 1,000,000 input * $0.30 + 100,000 output * $2.50 = $0.30 + $0.25
        var pricing = UsageCostCalculator.ResolvePricing(Gemini(), "gemini-3.5-flash-lite", Today);

        Assert.Equal(0.55m, UsageCostCalculator.Calculate(pricing, 1_000_000, 100_000));
    }
}
