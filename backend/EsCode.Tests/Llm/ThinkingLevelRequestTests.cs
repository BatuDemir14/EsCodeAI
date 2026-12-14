using System.Text.Json;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Llm;

/// <summary>
/// How the thinking level reaches the request body of both clients, and the retry without the parameter when a
/// model rejects it. The provider is a scripted <see cref="FakeLlmHttpHandler"/>; parameter names follow the
/// public documentation and were not checked against live endpoints.
/// </summary>
public sealed class ThinkingLevelRequestTests : IDisposable
{
    private const string ThinkingRejectedBody =
        "{\"type\":\"error\",\"error\":{\"type\":\"invalid_request_error\",\"message\":\"thinking: this model does not support extended thinking\"}}";

    private readonly FakeLlmHttpHandler _handler = new();
    private readonly RecordingWait _wait = new();

    public void Dispose() => _handler.Dispose();

    private AnthropicLlmClient Anthropic() => new(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync));
    private OpenAiCompatibleLlmClient OpenAi() => new(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync));

    private static LlmCompletionRequest AnthropicRequest(string modelId, ThinkingLevel level, List<LlmChatMessage>? messages = null) => new(
        new LlmProviderConfig { Id = "anthropic", Kind = LlmProviderKind.Anthropic, BaseUrl = "https://anthropic.test" },
        string.Empty,
        modelId,
        messages ?? [new LlmChatMessage("user", "Hi")],
        null,
        Temperature: 0.2,
        MaxTokens: 4096,
        Thinking: level);

    private static LlmCompletionRequest OpenAiRequest(ThinkingLevel level, List<LlmToolDefinition>? tools = null) => new(
        new LlmProviderConfig { Id = "openai", Kind = LlmProviderKind.OpenAiCompatible, BaseUrl = "http://provider.test/v1" },
        string.Empty,
        "model-x",
        [new LlmChatMessage("user", "Hi")],
        tools,
        Thinking: level);

    private static async Task<List<LlmStreamChunk>> CollectAsync(IAsyncEnumerable<LlmStreamChunk> stream)
    {
        var chunks = new List<LlmStreamChunk>();
        await foreach (var chunk in stream) chunks.Add(chunk);
        return chunks;
    }

    private JsonElement Body(int index) => JsonDocument.Parse(_handler.RequestBodies[index]).RootElement.Clone();

    // ---- Anthropic ----

    [Theory]
    [InlineData(ThinkingLevel.Low, 2000)]
    [InlineData(ThinkingLevel.Medium, 8000)]
    [InlineData(ThinkingLevel.High, 24000)]
    public async Task Anthropic_BudgetModel_SendsEnabledThinkingWithTheLevelBudget(ThinkingLevel level, int budget)
    {
        _handler.EnqueueSse(AnthropicSse.Text("ok"));

        await CollectAsync(Anthropic().StreamChatAsync(AnthropicRequest("claude-sonnet-4-5", level)));

        var body = Body(0);
        Assert.Equal("{\"type\":\"enabled\",\"budget_tokens\":" + budget + "}", body.GetProperty("thinking").GetRawText());
        // The budget must stay below max_tokens, and the answer keeps its own 4096.
        Assert.Equal(4096 + budget, body.GetProperty("max_tokens").GetInt32());
        Assert.False(body.TryGetProperty("temperature", out _));
        Assert.False(body.TryGetProperty("output_config", out _));
    }

    [Theory]
    [InlineData(ThinkingLevel.Low, "low", 2000)]
    [InlineData(ThinkingLevel.Medium, "medium", 8000)]
    [InlineData(ThinkingLevel.High, "high", 24000)]
    public async Task Anthropic_AdaptiveModel_SendsAdaptiveThinkingWithEffort(ThinkingLevel level, string effort, int reserve)
    {
        _handler.EnqueueSse(AnthropicSse.Text("ok"));

        await CollectAsync(Anthropic().StreamChatAsync(AnthropicRequest("claude-opus-5-5", level)));

        var body = Body(0);
        Assert.Equal("{\"type\":\"adaptive\",\"display\":\"summarized\"}", body.GetProperty("thinking").GetRawText());
        Assert.Equal("{\"effort\":\"" + effort + "\"}", body.GetProperty("output_config").GetRawText());
        Assert.Equal(4096 + reserve, body.GetProperty("max_tokens").GetInt32());
        Assert.False(body.TryGetProperty("temperature", out _));
    }

    [Theory]
    [InlineData("claude-sonnet-4-5", true)]
    [InlineData("claude-sonnet-4-6", true)]
    [InlineData("claude-opus-5-5", false)]
    public async Task Anthropic_Off_SendsNoThinkingFields(string modelId, bool expectsTemperature)
    {
        _handler.EnqueueSse(AnthropicSse.Text("ok"));

        await CollectAsync(Anthropic().StreamChatAsync(AnthropicRequest(modelId, ThinkingLevel.Off)));

        var body = Body(0);
        Assert.False(body.TryGetProperty("thinking", out _));
        Assert.False(body.TryGetProperty("output_config", out _));
        Assert.Equal(4096, body.GetProperty("max_tokens").GetInt32());
        // Claude 4.7+ rejects a custom temperature on every request, so only older families receive it.
        Assert.Equal(expectsTemperature, body.TryGetProperty("temperature", out _));
    }

    [Theory]
    [InlineData("claude-3-7-sonnet-20250219", true)]
    [InlineData("claude-opus-4-1-20250805", true)]
    [InlineData("claude-sonnet-4-20250514", true)]
    [InlineData("claude-haiku-4-5-20251001", true)]
    [InlineData("claude-sonnet-4-6", false)]
    [InlineData("claude-opus-4-7", false)]
    [InlineData("claude-haiku-5-5", false)]
    [InlineData("claude-fable-5-2", false)]
    [InlineData("some-future-model", false)]
    public async Task Anthropic_PicksTheThinkingShapeByModelFamily(string modelId, bool usesBudget)
    {
        _handler.EnqueueSse(AnthropicSse.Text("ok"));

        await CollectAsync(Anthropic().StreamChatAsync(AnthropicRequest(modelId, ThinkingLevel.Medium)));

        Assert.Equal(usesBudget ? "enabled" : "adaptive", Body(0).GetProperty("thinking").GetProperty("type").GetString());
    }

    [Fact]
    public async Task Anthropic_ChangingTheLevel_ChangesTheRequestBody()
    {
        var bodies = new List<string>();
        foreach (var level in new[] { ThinkingLevel.Off, ThinkingLevel.Low, ThinkingLevel.Medium, ThinkingLevel.High })
        {
            _handler.EnqueueSse(AnthropicSse.Text("ok"));
            await CollectAsync(Anthropic().StreamChatAsync(AnthropicRequest("claude-sonnet-4-6", level)));
            bodies.Add(_handler.RequestBodies[^1]);
        }

        Assert.Equal(4, bodies.Distinct().Count());
    }

    [Fact]
    public async Task Anthropic_ModelRejectsThinking_RetriesOnceWithoutIt_AndReportsIt()
    {
        _handler.EnqueueStatus(400, ThinkingRejectedBody).EnqueueSse(AnthropicSse.Text("answer without thinking"));

        var chunks = await CollectAsync(Anthropic().StreamChatAsync(AnthropicRequest("claude-3-5-haiku-latest", ThinkingLevel.High)));

        Assert.Equal(2, _handler.RequestCount);
        Assert.True(Body(0).TryGetProperty("thinking", out _));
        var retry = Body(1);
        Assert.False(retry.TryGetProperty("thinking", out _));
        Assert.False(retry.TryGetProperty("output_config", out _));
        Assert.Equal(4096, retry.GetProperty("max_tokens").GetInt32());
        Assert.Equal(Body(0).GetProperty("messages").GetRawText(), retry.GetProperty("messages").GetRawText());
        Assert.Single(chunks, c => c.Notice == LlmStreamNotice.ThinkingUnsupported);
        Assert.Equal("answer without thinking", string.Concat(chunks.Select(c => c.ContentDelta)));
    }

    [Fact]
    public async Task Anthropic_RetryWithoutThinkingAlsoFails_SurfacesThatError_WithNoNotice()
    {
        _handler.EnqueueStatus(400, ThinkingRejectedBody).EnqueueStatus(400, "{\"error\":{\"message\":\"messages: roles must alternate\"}}");

        var chunks = new List<LlmStreamChunk>();
        var error = await Assert.ThrowsAsync<LlmApiException>(async () =>
        {
            await foreach (var chunk in Anthropic().StreamChatAsync(AnthropicRequest("claude-opus-5-5", ThinkingLevel.Low))) chunks.Add(chunk);
        });

        Assert.Equal(2, _handler.RequestCount);
        Assert.Contains("roles must alternate", error.ProviderMessage);
        Assert.DoesNotContain(chunks, c => c.Notice == LlmStreamNotice.ThinkingUnsupported);
    }

    [Fact]
    public async Task Anthropic_BadRequestWithThinkingOff_IsNotRetried()
    {
        _handler.EnqueueStatus(400, ThinkingRejectedBody);

        await Assert.ThrowsAsync<LlmApiException>(() => CollectAsync(Anthropic().StreamChatAsync(AnthropicRequest("claude-opus-5-5", ThinkingLevel.Off))));

        Assert.Equal(1, _handler.RequestCount);
    }

    [Fact]
    public async Task Anthropic_ThinkingBlocks_AreReturnedUnchangedWithTheToolCallOnTheNextRequest()
    {
        _handler.EnqueueSse(AnthropicSse.ThinkingThenToolCall("I should read the file.", "sig-ABC", "redacted-XYZ", "read_file", "{\"path\":\"a.ts\"}"));
        var first = await CollectAsync(Anthropic().StreamChatAsync(AnthropicRequest("claude-sonnet-4-5", ThinkingLevel.Medium)));

        Assert.Equal("I should read the file.", string.Concat(first.Select(c => c.ReasoningDelta)));
        var call = Assert.Single(first, c => c.CompletedToolCall is not null).CompletedToolCall!;
        Assert.Equal("{\"path\":\"a.ts\"}", call.ArgumentsJson);

        _handler.EnqueueSse(AnthropicSse.Text("done"));
        await CollectAsync(Anthropic().StreamChatAsync(AnthropicRequest("claude-sonnet-4-5", ThinkingLevel.Medium,
        [
            new LlmChatMessage("user", "Read a.ts"),
            new LlmChatMessage("assistant", "Reading.", ToolCalls: [call]),
            new LlmChatMessage("tool", "file body", ToolCallId: call.Id, Name: call.Name)
        ])));

        var assistant = Body(1).GetProperty("messages")[1].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal(["thinking", "redacted_thinking", "text", "tool_use"], assistant.Select(b => b.GetProperty("type").GetString()!).ToArray());
        Assert.Equal("{\"type\":\"thinking\",\"thinking\":\"I should read the file.\",\"signature\":\"sig-ABC\"}", assistant[0].GetRawText());
        Assert.Equal("{\"type\":\"redacted_thinking\",\"data\":\"redacted-XYZ\"}", assistant[1].GetRawText());
        Assert.Equal("toolu_1", assistant[3].GetProperty("id").GetString());
    }

    // ---- OpenAI-compatible ----

    [Theory]
    [InlineData(ThinkingLevel.Low, "low")]
    [InlineData(ThinkingLevel.Medium, "medium")]
    [InlineData(ThinkingLevel.High, "high")]
    public async Task OpenAi_SendsReasoningEffortForTheLevel(ThinkingLevel level, string effort)
    {
        _handler.EnqueueOpenAiText("ok");

        await CollectAsync(OpenAi().StreamChatAsync(OpenAiRequest(level)));

        Assert.Equal(effort, Body(0).GetProperty("reasoning_effort").GetString());
    }

    [Fact]
    public async Task OpenAi_Off_SendsNoReasoningEffort()
    {
        _handler.EnqueueOpenAiText("ok");

        await CollectAsync(OpenAi().StreamChatAsync(OpenAiRequest(ThinkingLevel.Off)));

        Assert.False(Body(0).TryGetProperty("reasoning_effort", out _));
    }

    [Fact]
    public async Task OpenAi_ModelRejectsReasoningEffort_RetriesOnceWithoutIt_AndReportsIt()
    {
        _handler
            .EnqueueStatus(400, "{\"error\":{\"message\":\"Unrecognized request argument supplied: reasoning_effort\"}}")
            .EnqueueOpenAiText("plain answer");

        var chunks = await CollectAsync(OpenAi().StreamChatAsync(OpenAiRequest(ThinkingLevel.High)));

        Assert.Equal(2, _handler.RequestCount);
        Assert.Equal("high", Body(0).GetProperty("reasoning_effort").GetString());
        Assert.False(Body(1).TryGetProperty("reasoning_effort", out _));
        Assert.True(Body(1).TryGetProperty("stream_options", out _)); // nothing else was degraded
        Assert.Single(chunks, c => c.Notice == LlmStreamNotice.ThinkingUnsupported);
        Assert.Equal("plain answer", string.Concat(chunks.Select(c => c.ContentDelta)));
    }

    [Fact]
    public async Task OpenAi_RetryWithoutReasoningAlsoFails_SurfacesThatError()
    {
        _handler.EnqueueStatus(400, "{\"error\":{\"message\":\"bad request\"}}").EnqueueStatus(400, "{\"error\":{\"message\":\"model not loaded\"}}");

        var error = await Assert.ThrowsAsync<LlmApiException>(() => CollectAsync(OpenAi().StreamChatAsync(OpenAiRequest(ThinkingLevel.Medium))));

        Assert.Equal(2, _handler.RequestCount);
        Assert.Contains("model not loaded", error.ProviderMessage);
    }

    [Fact]
    public async Task OpenAi_StreamOptionsRejection_KeepsReasoningEffortOnTheRetry()
    {
        _handler.EnqueueStatus(400, "{\"error\":{\"message\":\"Unknown field: stream_options\"}}").EnqueueOpenAiText("ok");

        var chunks = await CollectAsync(OpenAi().StreamChatAsync(OpenAiRequest(ThinkingLevel.Low)));

        Assert.Equal(2, _handler.RequestCount);
        Assert.False(Body(1).TryGetProperty("stream_options", out _));
        Assert.Equal("low", Body(1).GetProperty("reasoning_effort").GetString());
        Assert.DoesNotContain(chunks, c => c.Notice == LlmStreamNotice.ThinkingUnsupported);
    }

    [Fact]
    public async Task OpenAi_CachedPromptTokens_AreReported()
    {
        _handler.EnqueueSse(
            "data: {\"choices\":[{\"delta\":{\"content\":\"hi\"}}]}\n\n" +
            "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":2006,\"completion_tokens\":300,\"prompt_tokens_details\":{\"cached_tokens\":1920}}}\n\n" +
            "data: [DONE]\n\n");

        var chunks = await CollectAsync(OpenAi().StreamChatAsync(OpenAiRequest(ThinkingLevel.Off)));

        var usage = Assert.Single(chunks, c => c.PromptTokens.HasValue);
        Assert.Equal(2006, usage.PromptTokens);
        Assert.Equal(1920, usage.CacheReadTokens);
        Assert.Null(usage.CacheCreationTokens);
    }

    // ---- Agent loop ----

    [Fact]
    public async Task AgentTurn_PassesTheChosenLevelToTheClient_AndUnknownValuesMeanOff()
    {
        using var host = new AgentTestHost();
        var streamer = host.Get<LlmTurnStreamer>();

        foreach (var (wire, expected) in new[] { ("high", ThinkingLevel.High), ("LOW", ThinkingLevel.Low), ("off", ThinkingLevel.Off), ("turbo", ThinkingLevel.Off) })
        {
            var state = await host.CreateStateAsync(thinkingLevel: wire);
            host.Llm.EnqueueText("ok");
            await AgentTestHost.CollectAsync(streamer.StreamAsync(state, new LlmTurnResult()));
            Assert.Equal(expected, host.Llm.Requests[^1].Thinking);
        }

        var noLevel = await host.CreateStateAsync();
        host.Llm.EnqueueText("ok");
        await AgentTestHost.CollectAsync(streamer.StreamAsync(noLevel, new LlmTurnResult()));
        Assert.Equal(ThinkingLevel.Off, host.Llm.Requests[^1].Thinking);
    }

    [Fact]
    public async Task AgentTurn_ModelThatRejectedThinking_EmitsOneEvent_AndIsNotAskedAgain()
    {
        using var host = new AgentTestHost();
        var streamer = host.Get<LlmTurnStreamer>();

        var first = await host.CreateStateAsync(thinkingLevel: "high");
        host.Llm.EnqueueChunks(new LlmStreamChunk(Notice: LlmStreamNotice.ThinkingUnsupported), new LlmStreamChunk(ContentDelta: "ok"));
        var firstEvents = await AgentTestHost.CollectAsync(streamer.StreamAsync(first, new LlmTurnResult()));

        var second = await host.CreateStateAsync(thinkingLevel: "high");
        host.Llm.EnqueueText("ok");
        var secondEvents = await AgentTestHost.CollectAsync(streamer.StreamAsync(second, new LlmTurnResult()));

        var notice = Assert.Single(firstEvents, e => e.Type == "thinking_unsupported");
        Assert.Equal(LlmTurnStreamer.ThinkingUnsupportedNotice, notice.Text);
        Assert.Equal(ThinkingLevel.High, host.Llm.Requests[0].Thinking);
        Assert.Equal(ThinkingLevel.Off, host.Llm.Requests[1].Thinking);
        Assert.DoesNotContain(secondEvents, e => e.Type == "thinking_unsupported");
    }

    [Fact]
    public void ThinkingBudget_IsTakenOutOfTheInputBudget_ButNeverMoreThanHalf()
    {
        Assert.Equal(100_000, TokenBudgetCalculator.ReserveForThinking(100_000, ThinkingLevel.Off));
        Assert.Equal(98_000, TokenBudgetCalculator.ReserveForThinking(100_000, ThinkingLevel.Low));
        Assert.Equal(92_000, TokenBudgetCalculator.ReserveForThinking(100_000, ThinkingLevel.Medium));
        Assert.Equal(76_000, TokenBudgetCalculator.ReserveForThinking(100_000, ThinkingLevel.High));
        Assert.Equal(10_000, TokenBudgetCalculator.ReserveForThinking(20_000, ThinkingLevel.High));
    }
}
