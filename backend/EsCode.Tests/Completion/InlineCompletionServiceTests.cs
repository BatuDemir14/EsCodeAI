using System.Net;
using EsCode.Application.Models;
using EsCode.Application.Services.Completion;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Llm;
using Microsoft.Extensions.Logging;

namespace EsCode.Tests.Completion;

/// <summary>The completion service over real settings with a fake model (and once with the real HTTP client).</summary>
public sealed class InlineCompletionServiceTests
{
    [Fact]
    public async Task WhenSwitchedOff_NothingIsSentToTheModel()
    {
        var llm = new FakeCompletionLlm().EnqueueText("  return a + b;");
        using var harness = new CompletionServiceHarness(llm);

        var response = await harness.Service.CompleteAsync(CompletionServiceHarness.Request());

        Assert.Equal(InlineCompletionStatus.Disabled, response.Status);
        Assert.Equal(string.Empty, response.Completion);
        Assert.Empty(llm.Requests);
    }

    [Theory]
    [InlineData(".env")]
    [InlineData("config/.env.local")]
    [InlineData("certs/server.key")]
    [InlineData("node_modules/pkg/index.js")]
    public async Task SecretOrIgnoredFiles_AreNeverSent(string path)
    {
        var llm = new FakeCompletionLlm();
        using var harness = new CompletionServiceHarness(llm);
        await harness.EnableAsync();

        var response = await harness.Service.CompleteAsync(CompletionServiceHarness.Request(path, "API_KEY=", "\n"));

        Assert.Equal(InlineCompletionStatus.Skipped, response.Status);
        Assert.Empty(llm.Requests);
    }

    [Fact]
    public async Task BinaryText_IsNeverSent()
    {
        var llm = new FakeCompletionLlm();
        using var harness = new CompletionServiceHarness(llm);
        await harness.EnableAsync();

        var response = await harness.Service.CompleteAsync(CompletionServiceHarness.Request("data/blob.ts", "a\0b", ""));

        Assert.Equal(InlineCompletionStatus.Skipped, response.Status);
        Assert.Empty(llm.Requests);
    }

    [Fact]
    public async Task UsesTheCompletionModel_WithA256TokenCap_AndReturnsTheCleanedInsertion()
    {
        var llm = new FakeCompletionLlm().EnqueueText("```ts\n  return a + b;\n}\n```");
        using var harness = new CompletionServiceHarness(llm);
        await harness.EnableAsync("local-lmstudio", "tiny-coder");

        var response = await harness.Service.CompleteAsync(CompletionServiceHarness.Request());

        Assert.Equal(InlineCompletionStatus.Ok, response.Status);
        Assert.Equal("  return a + b;", response.Completion);
        var call = Assert.Single(llm.Requests);
        Assert.Equal("tiny-coder", call.ModelId);
        Assert.Equal("local-lmstudio", call.Provider.Id);
        Assert.Equal(256, call.MaxTokens);
        Assert.Null(call.Tools);
        Assert.Contains("function add(a, b) {\n<CURSOR>\n}", call.Messages[^1].Content);
    }

    [Fact]
    public async Task WithoutACompletionModel_TheDefaultChatModelIsUsed()
    {
        var llm = new FakeCompletionLlm().EnqueueText("1");
        using var harness = new CompletionServiceHarness(llm);
        await harness.EnableAsync();
        var settings = await harness.Settings.GetSettingsAsync();

        await harness.Service.CompleteAsync(CompletionServiceHarness.Request());

        Assert.Equal(settings.DefaultModelId, Assert.Single(llm.Requests).ModelId);
    }

    [Fact]
    public async Task ProviderError_IsLoggedWithoutItsText_ReturnsEmpty_AndBacksOff()
    {
        var llm = new FakeCompletionLlm()
            .EnqueueFailure(new LlmApiException(LlmErrorKind.RateLimit, 429, "quota for prompt 'function add' exceeded"))
            .EnqueueText("never used");
        using var harness = new CompletionServiceHarness(llm);
        await harness.EnableAsync();

        var failed = await harness.Service.CompleteAsync(CompletionServiceHarness.Request());
        var during = await harness.Service.CompleteAsync(CompletionServiceHarness.Request());

        Assert.Equal(InlineCompletionResponse.Empty(InlineCompletionStatus.Error), failed);
        Assert.Equal(InlineCompletionStatus.BackingOff, during.Status);
        Assert.Single(llm.Requests);
        var (level, message) = Assert.Single(harness.Logger.Entries, e => e.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains("RateLimit", message);
        Assert.Contains("429", message);
        Assert.DoesNotContain("function add", message);
        Assert.DoesNotContain(harness.Logger.Entries, e => e.Message.Contains("function add"));

        harness.Clock.Advance(InlineCompletionBackoff.InitialDelay);
        var after = await harness.Service.CompleteAsync(CompletionServiceHarness.Request());
        Assert.Equal(InlineCompletionStatus.Ok, after.Status);
        Assert.Equal(0, harness.Backoff.ConsecutiveFailures);
    }

    [Fact]
    public async Task Timeout_ReturnsAnEmptySuggestion_CancelsTheModelCall_AndBacksOff()
    {
        var llm = new FakeCompletionLlm().EnqueueBlockUntilCancelled();
        using var harness = new CompletionServiceHarness(llm, timeout: TimeSpan.FromMilliseconds(100));
        await harness.EnableAsync();

        var response = await harness.Service.CompleteAsync(CompletionServiceHarness.Request());

        Assert.Equal(InlineCompletionResponse.Empty(InlineCompletionStatus.Timeout), response);
        Assert.True(llm.CancellationObserved.Task.IsCompleted);
        Assert.True(harness.Backoff.IsBackingOff);
        Assert.Equal(1, harness.Usage.Snapshot().Failures);
    }

    [Fact]
    public async Task CallerCancellation_CancelsTheModelCall_WithoutBackoffOrLogging()
    {
        var llm = new FakeCompletionLlm().EnqueueBlockUntilCancelled();
        using var harness = new CompletionServiceHarness(llm);
        await harness.EnableAsync();
        using var cts = new CancellationTokenSource();

        var pending = harness.Service.CompleteAsync(CompletionServiceHarness.Request(), cts.Token);
        await llm.CallStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await llm.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(harness.Backoff.IsBackingOff);
        Assert.Equal(0, harness.Usage.Snapshot().Requests);
        Assert.DoesNotContain(harness.Logger.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task CallerCancellation_CancelsTheProviderHttpRequest()
    {
        var httpCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var httpStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new FakeLlmHttpHandler();
        handler.EnqueueResponse(async (_, ct) =>
        {
            httpStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                httpCancelled.TrySetResult();
                throw;
            }
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var client = new OpenAiCompatibleLlmClient(new HttpClient(handler), new LlmRetryPolicy(new RecordingWait().WaitAsync));
        using var harness = new CompletionServiceHarness(client);
        await harness.EnableAsync();
        using var cts = new CancellationTokenSource();

        var pending = harness.Service.CompleteAsync(CompletionServiceHarness.Request(), cts.Token);
        await httpStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await httpCancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, handler.RequestCount);
        var body = System.Text.Json.JsonElement.Parse(handler.RequestBodies[0]);
        Assert.Equal(256, body.GetProperty("max_tokens").GetInt32());
        Assert.Contains("<CURSOR>", body.GetProperty("messages")[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task Usage_CountsTokensAndPricedCost_SeparatelyFromChat()
    {
        var llm = new FakeCompletionLlm().EnqueueText("1", promptTokens: 1_000, completionTokens: 100).EnqueueText("2", 500, 50);
        using var harness = new CompletionServiceHarness(llm);
        var provider = (await harness.Settings.GetProviderAsync("local-lmstudio"))!;
        provider.Models.Add(new EsCode.Domain.Entities.LlmModelInfo { Id = "priced", InputPricePerMTok = 1m, OutputPricePerMTok = 4m });
        await harness.Settings.SaveProviderAsync(provider, null);
        await harness.EnableAsync("local-lmstudio", "priced");

        await harness.Service.CompleteAsync(CompletionServiceHarness.Request());
        await harness.EnableAsync("local-lmstudio", "unpriced");
        await harness.Service.CompleteAsync(CompletionServiceHarness.Request());

        var usage = harness.Usage.Snapshot();
        Assert.Equal(2, usage.Requests);
        Assert.Equal(1_500, usage.PromptTokens);
        Assert.Equal(150, usage.CompletionTokens);
        Assert.Equal(0.0014m, usage.EstimatedCostUsd);
        Assert.Equal(1, usage.UnpricedCalls);
    }
}
