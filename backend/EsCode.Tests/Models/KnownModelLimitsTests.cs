using EsCode.Application.Services;
using EsCode.Application.Services.Agent;
using EsCode.Application.Services.Models;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Models;

/// <summary>Documented context windows of known models, and which value wins over which.</summary>
public sealed class KnownModelLimitsTests
{
    [Theory]
    [InlineData("gemini-3.6-flash", 1_048_576, 65_536)]
    [InlineData("models/gemini-3.5-flash-lite", 1_048_576, 65_536)]
    [InlineData("gemini-flash-latest", 1_048_576, 65_536)]
    [InlineData("GEMINI-4-CARBON", 1_048_576, 65_536)]
    [InlineData("gemini-2.5-flash-lite", 1_048_576, 65_536)]
    [InlineData("claude-opus-5-5", 1_000_000, 128_000)]
    [InlineData("claude-sonnet-4-5-20250929", 200_000, 64_000)]
    [InlineData("claude-opus-4-1", 200_000, 32_000)]
    [InlineData("claude-opus-4", 200_000, 32_000)]
    [InlineData("gpt-6.3-astra", 1_050_000, 128_000)]
    [InlineData("gpt-5.4-mini", 400_000, 128_000)]
    [InlineData("openai/gpt-5.4", 1_050_000, 128_000)]
    public void Find_ReturnsTheDocumentedLimits(string modelId, int window, int maxOutput)
    {
        var limits = KnownModelLimits.Find(modelId);

        Assert.NotNull(limits);
        Assert.Equal(window, limits!.ContextWindow);
        Assert.Equal(maxOutput, limits.MaxOutputTokens);
    }

    [Theory]
    [InlineData("google/gemma-4-31b-it", 256_000)]
    [InlineData("gemma-4-26b-a4b-qat", 256_000)]
    [InlineData("gemma-4-e4b", 128_000)]
    public void Find_KnowsGemmaContextButNoOutputLimit(string modelId, int window)
    {
        var limits = KnownModelLimits.Find(modelId);

        Assert.Equal(window, limits!.ContextWindow);
        Assert.Null(limits.MaxOutputTokens);
    }

    [Theory]
    [InlineData("gemini-3.5-flash")] // not documented on the model pages: no guess
    [InlineData("gemini-3.8-flash-tts")]
    [InlineData("gemini-2.5-flash-lite-tts")]
    [InlineData("google/gemma-4-12b-qat")]
    [InlineData("claude-opus-4-9")]
    [InlineData("gpt-5.4-nano")]
    [InlineData("qwen3-coder")]
    [InlineData("")]
    [InlineData(null)]
    public void Find_LeavesUnknownModelsOut(string? modelId)
    {
        Assert.Null(KnownModelLimits.Find(modelId));
    }

    [Fact]
    public void ApplyTo_ReplacesTheGenericDefault_ButNeverAUserValueOrAReportedOne()
    {
        var defaulted = new LlmModelInfo { Id = "gemini-3.6-flash" };
        var userSet = new LlmModelInfo { Id = "gemini-3.6-flash", ContextWindow = 32768, MaxOutputTokens = 4096, LimitsUserSet = true };
        var reported = new LlmModelInfo { Id = "claude-opus-4-5", ContextWindow = 150_000, MaxOutputTokens = 8192 };
        var unknown = new LlmModelInfo { Id = "my-local-model" };

        Assert.True(KnownModelLimits.ApplyTo(defaulted));
        Assert.False(KnownModelLimits.ApplyTo(userSet));
        Assert.False(KnownModelLimits.ApplyTo(reported));
        Assert.False(KnownModelLimits.ApplyTo(unknown));

        Assert.Equal((1_048_576, 65_536), (defaulted.ContextWindow, defaulted.MaxOutputTokens));
        Assert.Equal((32768, 4096), (userSet.ContextWindow, userSet.MaxOutputTokens));
        Assert.Equal((150_000, 8192), (reported.ContextWindow, reported.MaxOutputTokens));
        Assert.Equal((32768, 4096), (unknown.ContextWindow, unknown.MaxOutputTokens));
    }

    [Fact]
    public void Effective_Precedence_UserValue_ThenKnownTable_ThenDefault()
    {
        var provider = new LlmProviderConfig
        {
            Models =
            {
                new LlmModelInfo { Id = "gemini-3.6-flash" },
                new LlmModelInfo { Id = "gemini-3.5-flash-lite", ContextWindow = 50_000, MaxOutputTokens = 2000, LimitsUserSet = true },
                new LlmModelInfo { Id = "my-local-model" }
            }
        };

        Assert.Equal(new ModelLimits(1_048_576, 65_536), KnownModelLimits.Effective(provider, "gemini-3.6-flash"));
        Assert.Equal(new ModelLimits(50_000, 2000), KnownModelLimits.Effective(provider, "gemini-3.5-flash-lite"));
        Assert.Equal(new ModelLimits(32768, 4096), KnownModelLimits.Effective(provider, "my-local-model"));
        Assert.Equal(new ModelLimits(1_000_000, 128_000), KnownModelLimits.Effective(provider, "claude-opus-5-5"));
        Assert.Equal(new ModelLimits(32768, null), KnownModelLimits.Effective(provider, "not-listed"));

        // Effective never changes the stored model.
        Assert.Equal(32768, provider.Models[0].ContextWindow);
    }

    [Fact]
    public void TokenBudget_FollowsTheKnownWindow_ForAStoredGeminiModelWithTheOldDefault()
    {
        var provider = new LlmProviderConfig { Models = { new LlmModelInfo { Id = "gemini-flash-latest" } } };
        var settings = new AppSettings { DefaultMaxTokens = 8192 };

        var (input, output) = TokenBudgetCalculator.Resolve(provider, "gemini-flash-latest", settings);

        Assert.Equal(TokenBudgetCalculator.Calculate(1_048_576, 65_536, 8192), (input, output));
        Assert.True(input > 1_000_000, $"input budget {input} still looks like the 32k default");
        Assert.Equal(1_048_576, ModelCapabilityService.ResolveProfile(provider, "gemini-flash-latest").ContextWindow);
    }

    [Fact]
    public void TokenBudget_UsesTheUserValue_EvenWhenItEqualsTheOldDefault()
    {
        var provider = new LlmProviderConfig
        {
            Models = { new LlmModelInfo { Id = "gemini-flash-latest", ContextWindow = 32768, MaxOutputTokens = 4096, LimitsUserSet = true } }
        };

        Assert.Equal(
            TokenBudgetCalculator.Calculate(32768, 4096, 8192),
            TokenBudgetCalculator.Resolve(provider, "gemini-flash-latest", new AppSettings { DefaultMaxTokens = 8192 }));
    }

    [Fact]
    public void Merge_KeepsPricesUserLimitsAndUnknownDefaults_AndDropsModelsNoLongerListed()
    {
        var stored = new List<LlmModelInfo>
        {
            new() { Id = "gemini-3.6-flash", InputPricePerMTok = 1m, OutputPricePerMTok = 2m },
            new() { Id = "gemini-3.5-flash-lite", ContextWindow = 40_000, MaxOutputTokens = 1000, LimitsUserSet = true },
            new() { Id = "gone-model" }
        };
        var discovered = new List<LlmModelInfo>
        {
            new() { Id = "gemini-3.6-flash" },
            new() { Id = "gemini-3.5-flash-lite" },
            new() { Id = "brand-new-model" }
        };

        var merged = DiscoveredModelMerger.Merge(stored, discovered);

        Assert.Equal(["gemini-3.6-flash", "gemini-3.5-flash-lite", "brand-new-model"], merged.Select(m => m.Id));
        Assert.Equal((1m, 2m), (merged[0].InputPricePerMTok, merged[0].OutputPricePerMTok));
        Assert.Equal(1_048_576, merged[0].ContextWindow);
        Assert.Equal((40_000, 1000, true), (merged[1].ContextWindow, merged[1].MaxOutputTokens, merged[1].LimitsUserSet));
        Assert.Equal(32768, merged[2].ContextWindow);
    }
}
