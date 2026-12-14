using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Llm;

/// <summary>The first-byte timeout comes from the settings, is clamped, and grows with the thinking level.</summary>
public sealed class FirstByteTimeoutTests : IDisposable
{
    private readonly FakeLlmHttpHandler _handler = new();

    public void Dispose() => _handler.Dispose();

    [Theory]
    [InlineData(120, ThinkingLevel.Off, 120)]
    [InlineData(120, ThinkingLevel.Low, 180)]
    [InlineData(120, ThinkingLevel.Medium, 240)]
    [InlineData(120, ThinkingLevel.High, 360)]
    [InlineData(300, ThinkingLevel.High, 600)] // never above the 600 s ceiling
    [InlineData(5, ThinkingLevel.Off, 15)] // below the floor
    [InlineData(5000, ThinkingLevel.Off, 600)]
    [InlineData(0, ThinkingLevel.Off, 120)] // missing in an old settings file
    [InlineData(60, ThinkingLevel.Medium, 120)]
    public void FirstByte_IsClampedAndScaledForThinking(int configuredSeconds, ThinkingLevel thinking, int expectedSeconds)
    {
        var settings = new AppSettings { LlmFirstByteTimeoutSeconds = configuredSeconds };

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), LlmTimeouts.FirstByte(settings, thinking));
    }

    [Fact]
    public void Default_Is120Seconds()
    {
        Assert.Equal(120, new AppSettings().LlmFirstByteTimeoutSeconds);
        Assert.Equal(TimeSpan.FromSeconds(120), LlmTimeouts.FirstByte(new AppSettings(), ThinkingLevel.Off));
    }

    [Fact]
    public async Task TheRequestTimeout_OverridesTheClientDefault()
    {
        // The client default (10 minutes) would never fire in this test; the request's 100 ms does.
        var client = new OpenAiCompatibleLlmClient(
            new HttpClient(_handler), new LlmRetryPolicy(new RecordingWait().WaitAsync), firstByteTimeout: TimeSpan.FromMinutes(10));
        _handler.EnqueueResponse(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        });
        var request = new LlmCompletionRequest(
            new LlmProviderConfig { Id = "p", BaseUrl = "http://provider.test/v1" },
            string.Empty,
            "m",
            [new LlmChatMessage("user", "hi")],
            null,
            FirstByteTimeout: TimeSpan.FromMilliseconds(100));

        var error = await Assert.ThrowsAsync<LlmApiException>(async () =>
        {
            await foreach (var _ in client.StreamChatAsync(request))
            {
            }
        });

        Assert.Equal(LlmErrorKind.NoResponse, error.Kind);
        Assert.Contains("within 0.1 s (first-byte timeout)", error.ProviderMessage);
    }

    [Fact]
    public async Task ATurn_SendsTheConfiguredTimeout_ScaledByItsThinkingLevel()
    {
        using var host = new AgentTestHost();
        var settingsService = host.Get<EsCode.Application.Interfaces.ISettingsService>();
        var settings = await settingsService.GetSettingsAsync();
        settings.LlmFirstByteTimeoutSeconds = 90;
        await settingsService.SaveSettingsAsync(settings);
        var plain = await host.CreateStateAsync();
        var thinking = await host.CreateStateAsync(thinkingLevel: "high");
        host.Llm.EnqueueText("a");
        host.Llm.EnqueueText("b");

        await AgentTestHost.CollectAsync(host.Get<LlmTurnStreamer>().StreamAsync(plain, new LlmTurnResult()));
        await AgentTestHost.CollectAsync(host.Get<LlmTurnStreamer>().StreamAsync(thinking, new LlmTurnResult()));

        Assert.Equal(TimeSpan.FromSeconds(90), host.Llm.Requests[0].FirstByteTimeout);
        Assert.Equal(TimeSpan.FromSeconds(270), host.Llm.Requests[1].FirstByteTimeout);
    }
}
