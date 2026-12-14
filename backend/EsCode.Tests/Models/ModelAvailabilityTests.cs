using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Application.Services.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Agent;
using EsCode.Tests.Llm;

namespace EsCode.Tests.Models;

/// <summary>Stale or retired model ids: fallback to the provider default, a clear 404 error, and the unavailable mark.</summary>
public sealed class ModelAvailabilityTests
{
    private const string GeminiBaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai";
    private const string RetiredBody =
        "[{\"error\":{\"code\":404,\"message\":\"This model models/gemini-2.5-flash is no longer available to new users. Please update your code to use a newer model.\",\"status\":\"NOT_FOUND\"}}]";

    private static LlmProviderConfig Gemini(bool isLocal = false) => new()
    {
        Id = "gemini",
        Name = "Gemini",
        BaseUrl = GeminiBaseUrl,
        IsLocal = isLocal,
        DefaultModel = "gemini-3.5-flash-lite",
        Models =
        {
            new LlmModelInfo { Id = "gemini-3.5-flash-lite" },
            new LlmModelInfo { Id = "gemini-flash-latest" },
            new LlmModelInfo { Id = "gemini-2.5-flash", IsUnavailable = true }
        }
    };

    [Fact]
    public void UnknownModel_FallsBackToTheProviderDefault_WithANoticeNamingBoth()
    {
        var notices = new List<string>();

        var model = ModelAvailability.ResolveUsableModel(Gemini(), "models/gemini-3.6-flash", notices);

        Assert.Equal("gemini-3.5-flash-lite", model);
        var notice = Assert.Single(notices);
        Assert.Contains("models/gemini-3.6-flash", notice);
        Assert.Contains("gemini-3.5-flash-lite", notice);
    }

    [Fact]
    public void ModelMarkedUnavailable_FallsBackToo_ListedModelsAndPrefixSpellingsStay()
    {
        var notices = new List<string>();
        var provider = Gemini();

        Assert.Equal("gemini-3.5-flash-lite", ModelAvailability.ResolveUsableModel(provider, "gemini-2.5-flash", notices));
        Assert.Contains("kullanılamıyor", Assert.Single(notices));

        notices.Clear();
        Assert.Equal("gemini-flash-latest", ModelAvailability.ResolveUsableModel(provider, "gemini-flash-latest", notices));
        Assert.Equal("models/gemini-flash-latest", ModelAvailability.ResolveUsableModel(provider, "models/gemini-flash-latest", notices));
        Assert.Empty(notices);
    }

    [Fact]
    public void NoUsableDefault_OrLocalProvider_OrNoList_KeepsTheRequestedModel()
    {
        var notices = new List<string>();
        var badDefault = Gemini();
        badDefault.DefaultModel = "also-missing";
        var unavailableDefault = Gemini();
        unavailableDefault.DefaultModel = "gemini-2.5-flash";

        Assert.Equal("x", ModelAvailability.ResolveUsableModel(badDefault, "x", notices));
        Assert.Equal("x", ModelAvailability.ResolveUsableModel(unavailableDefault, "x", notices));
        Assert.Equal("x", ModelAvailability.ResolveUsableModel(Gemini(isLocal: true), "x", notices));
        Assert.Equal("x", ModelAvailability.ResolveUsableModel(new LlmProviderConfig { IsLocal = false, DefaultModel = "d" }, "x", notices));
        Assert.Empty(notices);
    }

    [Theory]
    [InlineData(404, RetiredBody, LlmErrorKind.ModelUnavailable)]
    [InlineData(404, "{\"error\":{\"message\":\"models/x is not found for API version v1beta\"}}", LlmErrorKind.ModelUnavailable)]
    [InlineData(404, "{\"error\":{\"code\":\"model_not_found\",\"message\":\"The model `gpt-x` does not exist\"}}", LlmErrorKind.ModelUnavailable)]
    [InlineData(400, "{\"error\":{\"code\":\"model_not_found\"}}", LlmErrorKind.ModelUnavailable)]
    [InlineData(404, "<html>Not Found</html>", LlmErrorKind.BadRequest)]
    [InlineData(400, "{\"error\":\"bad tools\"}", LlmErrorKind.BadRequest)]
    public void Classifier_SeparatesAMissingModelFromOtherRejections(int status, string body, LlmErrorKind expected)
    {
        Assert.Equal(expected, LlmErrorClassifier.ClassifyStatus(status, body));
        Assert.False(LlmErrorClassifier.FromResponse(status, body).IsRetryable);
    }

    [Fact]
    public void Presenter_NamesTheModel_AndCarriesProviderAndModel()
    {
        var error = LlmErrorPresenter.FromException(
            LlmErrorClassifier.FromResponse(404, RetiredBody), "gemini", "gemini-2.5-flash");

        Assert.Equal("ModelUnavailable", error.Kind);
        Assert.Equal(
            "Model artık kullanılamıyor: gemini-2.5-flash. Model Studio'da listeyi yenileyip başka bir model seçin.",
            error.UserMessage);
        Assert.Equal(("gemini", "gemini-2.5-flash"), (error.ProviderId, error.ModelId));
        Assert.Contains("no longer available", error.Detail);
    }

    [Fact]
    public async Task A404DuringATurn_IsAClearError_AndMarksTheModelUnavailable()
    {
        var handler = new FakeLlmHttpHandler().EnqueueStatus(404, RetiredBody);
        var client = new OpenAiCompatibleLlmClient(new HttpClient(handler), new LlmRetryPolicy(new RecordingWait().WaitAsync));
        using var host = new AgentTestHost(llmClient: client);
        var settings = host.Get<ISettingsService>();
        var provider = Gemini();
        provider.Models[2].IsUnavailable = false;
        provider.DefaultModel = "gemini-2.5-flash";
        await settings.SaveProviderAsync(provider, "fake-key");
        var state = await host.CreateStateAsync(providerId: "gemini", modelId: "gemini-2.5-flash");
        var result = new LlmTurnResult();

        await AgentTestHost.CollectAsync(host.Get<LlmTurnStreamer>().StreamAsync(state, result));

        Assert.Equal(1, handler.RequestCount); // not retried
        Assert.NotNull(result.Error);
        Assert.Equal("ModelUnavailable", result.Error!.Kind);
        Assert.StartsWith("Model artık kullanılamıyor: gemini-2.5-flash.", result.Error.UserMessage);
        var stored = (await settings.GetProviderAsync("gemini"))!.Models.Single(m => m.Id == "gemini-2.5-flash");
        Assert.True(stored.IsUnavailable);
        Assert.Contains("no longer available", stored.UnavailableReason);
    }

    [Fact]
    public async Task TurnSetup_ReplacesAStaleSettingsModel_AndAnnouncesIt()
    {
        using var host = new AgentTestHost();
        await host.Get<ISettingsService>().SaveProviderAsync(Gemini(), "fake-key");

        var state = await host.CreateStateAsync(providerId: "gemini", modelId: "models/gemini-3.6-flash");

        Assert.Equal("gemini-3.5-flash-lite", state.ModelId);
        Assert.Contains(state.SetupNotices, n => n.Contains("models/gemini-3.6-flash") && n.Contains("gemini-3.5-flash-lite"));
    }

    [Fact]
    public void Refresh_KeepsTheUnavailableMark()
    {
        var merged = DiscoveredModelMerger.Merge(
            [new LlmModelInfo { Id = "gemini-2.5-flash", IsUnavailable = true, UnavailableReason = "gone" }],
            [new LlmModelInfo { Id = "gemini-2.5-flash" }]);

        Assert.True(merged[0].IsUnavailable);
        Assert.Equal("gone", merged[0].UnavailableReason);
    }
}
