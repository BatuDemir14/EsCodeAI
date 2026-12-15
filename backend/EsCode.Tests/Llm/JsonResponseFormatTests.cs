using System.Text.Json;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Llm;

/// <summary>
/// JSON mode (<c>response_format</c>) on OpenAI-compatible endpoints: sent where the dialect supports it, dropped
/// with one retry when a model rejects it, and the finish reason that tells a cut-off answer apart.
/// </summary>
public sealed class JsonResponseFormatTests : IDisposable
{
    private readonly FakeLlmHttpHandler _handler = new();
    private readonly RecordingWait _wait = new();

    public void Dispose() => _handler.Dispose();

    private OpenAiCompatibleLlmClient Client() => new(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync));

    private static LlmCompletionRequest Request(string baseUrl, bool json, ThinkingLevel thinking = ThinkingLevel.Off) => new(
        new LlmProviderConfig { Id = "p", Kind = LlmProviderKind.OpenAiCompatible, BaseUrl = baseUrl },
        string.Empty,
        "gemini-3.5-flash",
        [new LlmChatMessage("user", "Hi")],
        null,
        Thinking: thinking,
        JsonResponse: json);

    private const string Gemini = "https://generativelanguage.googleapis.com/v1beta/openai";

    private static async Task<List<LlmStreamChunk>> CollectAsync(IAsyncEnumerable<LlmStreamChunk> stream)
    {
        var chunks = new List<LlmStreamChunk>();
        await foreach (var chunk in stream) chunks.Add(chunk);
        return chunks;
    }

    private JsonElement Body(int index) => JsonElement.Parse(_handler.RequestBodies[index]);

    [Fact]
    public async Task Gemini_GetsResponseFormatJsonObject_AndLowReasoning()
    {
        _handler.EnqueueOpenAiText("{}");

        await CollectAsync(Client().StreamChatAsync(Request(Gemini, json: true, ThinkingLevel.Low)));

        var body = Body(0);
        Assert.Equal("json_object", body.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Equal("low", body.GetProperty("reasoning_effort").GetString());
    }

    [Fact]
    public async Task PlainServers_AndRequestsWithoutJson_GetNoResponseFormat()
    {
        _handler.EnqueueOpenAiText("{}").EnqueueOpenAiText("{}");

        await CollectAsync(Client().StreamChatAsync(Request("http://127.0.0.1:1234/v1", json: true)));
        await CollectAsync(Client().StreamChatAsync(Request(Gemini, json: false)));

        Assert.False(Body(0).TryGetProperty("response_format", out _));
        Assert.False(Body(1).TryGetProperty("response_format", out _));
    }

    [Fact]
    public async Task ARejectedResponseFormat_IsRetriedOnceWithoutIt()
    {
        _handler
            .EnqueueStatus(400, "{\"error\":{\"message\":\"response_format json_object is not supported for this model\"}}")
            .EnqueueOpenAiText("ok");

        var chunks = await CollectAsync(Client().StreamChatAsync(Request(Gemini, json: true)));

        Assert.Equal(2, _handler.RequestCount);
        Assert.True(Body(0).TryGetProperty("response_format", out _));
        Assert.False(Body(1).TryGetProperty("response_format", out _));
        Assert.Equal("ok", string.Concat(chunks.Select(c => c.ContentDelta)));
    }

    [Fact]
    public async Task FinishReasonLength_IsReportedAfterTheText()
    {
        _handler.EnqueueSse(
            "data: {\"choices\":[{\"delta\":{\"content\":\"## Özet\"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\" kesil\"},\"finish_reason\":\"length\"}]}\n\n" +
            "data: [DONE]\n\n");

        var chunks = await CollectAsync(Client().StreamChatAsync(Request(Gemini, json: false)));

        Assert.Equal("## Özet kesil", string.Concat(chunks.Select(c => c.ContentDelta)));
        var finishIndex = chunks.FindIndex(c => c.FinishReason == LlmFinishReasons.Length);
        Assert.True(finishIndex > chunks.FindLastIndex(c => c.ContentDelta is not null));
    }
}
