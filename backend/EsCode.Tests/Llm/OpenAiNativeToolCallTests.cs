using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Llm;

/// <summary>
/// Request shape and fallback behaviour of the OpenAI-compatible client, with the provider replaced by a
/// scripted <see cref="FakeLlmHttpHandler"/>. Nothing here talks to a real endpoint.
/// </summary>
public sealed class OpenAiNativeToolCallTests : IDisposable
{
    private const string GeminiBaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai";
    private const string Signature = "EpoGCpcGAXLI2nx-signature-A";

    private readonly FakeLlmHttpHandler _handler = new();
    private readonly RecordingWait _wait = new();

    public void Dispose() => _handler.Dispose();

    private OpenAiCompatibleLlmClient Client(TimeSpan? firstByteTimeout = null) =>
        new(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync), firstByteTimeout: firstByteTimeout);

    private static List<LlmToolDefinition> Tools() =>
    [
        new("read_file", "Reads a file", new
        {
            type = "object",
            properties = new { path = new { type = "string" } },
            required = new[] { "path" }
        }),
        new("git_status", "Shows git status", new { type = "object", properties = new { } })
    ];

    private static LlmCompletionRequest Request(
        string baseUrl,
        string modelId,
        List<LlmChatMessage>? messages = null,
        bool withTools = true) => new(
        new LlmProviderConfig { Id = "p", Kind = LlmProviderKind.OpenAiCompatible, BaseUrl = baseUrl },
        string.Empty,
        modelId,
        messages ?? [new LlmChatMessage("system", "You are an agent."), new LlmChatMessage("user", "Read notes.txt")],
        withTools ? Tools() : null);

    private static async Task<List<LlmStreamChunk>> CollectAsync(IAsyncEnumerable<LlmStreamChunk> stream)
    {
        var chunks = new List<LlmStreamChunk>();
        await foreach (var chunk in stream) chunks.Add(chunk);
        return chunks;
    }

    private JsonElement Body(int index)
    {
        using var doc = JsonDocument.Parse(_handler.RequestBodies[index]);
        return doc.RootElement.Clone();
    }

    /// <summary>What Gemini streams for a tool call: no <c>index</c>, each call whole, signature on the first call only.</summary>
    private static string GeminiToolCallStream(params (string Id, string Name, string Args, string? Signature)[] calls)
    {
        var sse = new System.Text.StringBuilder();
        foreach (var call in calls)
        {
            var toolCall = new Dictionary<string, object?>
            {
                ["id"] = call.Id,
                ["type"] = "function",
                ["function"] = new { name = call.Name, arguments = call.Args }
            };
            if (call.Signature is not null)
            {
                toolCall["extra_content"] = new { google = new { thought_signature = call.Signature } };
            }
            var chunk = new { choices = new[] { new { delta = new { role = "assistant", tool_calls = new[] { toolCall } } } } };
            sse.Append("data: ").Append(JsonSerializer.Serialize(chunk)).Append("\n\n");
        }
        sse.Append("data: {\"choices\":[],\"usage\":{\"prompt_tokens\":40,\"completion_tokens\":9}}\n\n");
        sse.Append("data: [DONE]\n\n");
        return sse.ToString();
    }

    // ---- Gemini request shape ------------------------------------------------------------------------

    [Fact]
    public async Task GeminiRequest_UsesBareModelId_KeepsNativeTools_AndHasNoEmptyPropertiesMap()
    {
        _handler.EnqueueOpenAiText("ok");

        await CollectAsync(Client().StreamChatAsync(Request(GeminiBaseUrl, "models/gemini-3.5-flash")));

        Assert.Equal(GeminiBaseUrl + "/chat/completions", Assert.Single(_handler.RequestUris)!.ToString());
        var body = Body(0);
        Assert.Equal("gemini-3.5-flash", body.GetProperty("model").GetString());
        Assert.True(body.GetProperty("stream").GetBoolean());
        Assert.True(body.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());

        var tools = body.GetProperty("tools").EnumerateArray().ToList();
        Assert.Equal(["read_file", "git_status"], tools.Select(t => t.GetProperty("function").GetProperty("name").GetString()));
        Assert.All(tools, t => Assert.Equal("function", t.GetProperty("type").GetString()));
        Assert.Equal(
            "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"}},\"required\":[\"path\"]}",
            tools[0].GetProperty("function").GetProperty("parameters").GetRawText());
        // The parameterless tool is sent as a bare object schema, never with "properties": {}.
        Assert.Equal("{\"type\":\"object\"}", tools[1].GetProperty("function").GetProperty("parameters").GetRawText());
        Assert.DoesNotContain("\"properties\":{}", _handler.RequestBodies[0]);
        Assert.DoesNotContain("<tool_call>", _handler.RequestBodies[0]);
    }

    [Fact]
    public async Task GeminiToolCalls_AreReadWithoutIndex_AndCarryTheirThoughtSignature()
    {
        _handler.EnqueueSse(GeminiToolCallStream(
            ("call_a", "read_file", "{\"path\":\"notes.txt\"}", Signature),
            ("call_b", "git_status", "{}", null)));

        var chunks = await CollectAsync(Client().StreamChatAsync(Request(GeminiBaseUrl, "gemini-3.5-flash")));

        var calls = chunks.Where(c => c.CompletedToolCall is not null).Select(c => c.CompletedToolCall!).ToList();
        Assert.Equal(2, calls.Count);
        Assert.Equal(("call_a", "read_file", "{\"path\":\"notes.txt\"}"), (calls[0].Id, calls[0].Name, calls[0].ArgumentsJson));
        Assert.Equal(("call_b", "git_status", "{}"), (calls[1].Id, calls[1].Name, calls[1].ArgumentsJson));
        Assert.Equal($"{{\"google\":{{\"thought_signature\":\"{Signature}\"}}}}", calls[0].ProviderExtraJson);
        Assert.Null(calls[1].ProviderExtraJson);
        Assert.Equal(40, chunks[^1].PromptTokens);
    }

    [Fact]
    public async Task FollowUpRequest_EchoesTheThoughtSignature_OnTheAssistantToolCall()
    {
        _handler.EnqueueOpenAiText("The file has one note.");
        var history = new List<LlmChatMessage>
        {
            new("system", "You are an agent."),
            new("user", "Read notes.txt"),
            new("assistant", string.Empty, ToolCalls:
            [
                new LlmToolCall("call_a", "read_file", "{\"path\":\"notes.txt\"}", $"{{\"google\":{{\"thought_signature\":\"{Signature}\"}}}}"),
                new LlmToolCall("call_b", "git_status", "{}")
            ]),
            new("tool", "first note", ToolCallId: "call_a", Name: "read_file"),
            new("tool", "clean", ToolCallId: "call_b", Name: "git_status")
        };

        await CollectAsync(Client().StreamChatAsync(Request(GeminiBaseUrl, "gemini-3.5-flash", history)));

        var messages = Body(0).GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["system", "user", "assistant", "tool", "tool"], messages.Select(m => m.GetProperty("role").GetString()));

        var assistant = messages[2];
        Assert.Equal(JsonValueKind.Null, assistant.GetProperty("content").ValueKind);
        var toolCalls = assistant.GetProperty("tool_calls").EnumerateArray().ToList();
        Assert.Equal(Signature, toolCalls[0].GetProperty("extra_content").GetProperty("google").GetProperty("thought_signature").GetString());
        Assert.Equal("call_a", toolCalls[0].GetProperty("id").GetString());
        Assert.Equal("read_file", toolCalls[0].GetProperty("function").GetProperty("name").GetString());
        Assert.False(toolCalls[1].TryGetProperty("extra_content", out _));

        Assert.Equal("call_a", messages[3].GetProperty("tool_call_id").GetString());
        Assert.Equal("call_b", messages[4].GetProperty("tool_call_id").GetString());
    }

    [Fact]
    public async Task AgentTurnAgainstFakeGemini_StaysOnNativeToolCalls_AcrossTheToolRoundTrip()
    {
        _handler
            .EnqueueSse(GeminiToolCallStream(("call_a", "read_file", "{\"path\":\"notes.txt\"}", Signature)))
            .EnqueueOpenAiText("The file contains a single note.");

        using var host = new AgentTestHost(llmClient: Client());
        host.WriteFile("notes.txt", "first note");
        var settings = host.Get<ISettingsService>();
        var provider = (await settings.GetProviderAsync("local-lmstudio"))!;
        provider.BaseUrl = GeminiBaseUrl;
        await settings.SaveProviderAsync(provider, null);

        var events = await AgentTestHost.CollectAsync(host.Get<IAgentOrchestrator>().RunChatTurnAsync(
            new ChatTurnRequest("sess-gemini", "What is in notes.txt?", "ask", "local-lmstudio", "models/gemini-3.5-flash", host.Workspace)));

        Assert.Equal(2, _handler.RequestCount); // no 400, no fallback request
        Assert.Equal("read_file", Assert.Single(events, e => e.Type == "tool_start").Tool!.ToolName);
        Assert.DoesNotContain(events, e => e.Type is "notice" or "error");
        Assert.DoesNotContain(events, e => (e.Text ?? string.Empty).Contains("<tool_call", StringComparison.OrdinalIgnoreCase));
        Assert.All(_handler.RequestBodies, b => Assert.DoesNotContain("<tool_call>", b));

        var second = Body(1);
        Assert.Equal("gemini-3.5-flash", second.GetProperty("model").GetString());
        Assert.True(second.TryGetProperty("tools", out _));
        var echoed = second.GetProperty("messages").EnumerateArray()
            .Single(m => m.GetProperty("role").GetString() == "assistant" && m.TryGetProperty("tool_calls", out _))
            .GetProperty("tool_calls")[0];
        Assert.Equal(Signature, echoed.GetProperty("extra_content").GetProperty("google").GetProperty("thought_signature").GetString());
    }

    // ---- 400 handling --------------------------------------------------------------------------------

    [Fact]
    public async Task ToolsUnsupported400_FallsBackToTextProtocol_AndReportsANotice()
    {
        _handler
            .EnqueueStatus(400, "{\"error\":{\"message\":\"registry.ollama.ai/library/gemma:2b does not support tools\"}}")
            .EnqueueOpenAiText("<tool_call>{\"name\": \"read_file\", \"arguments\": {\"path\": \"notes.txt\"}}</tool_call>");

        var chunks = await CollectAsync(Client().StreamChatAsync(Request("http://localhost:11434/v1", "gemma:2b")));

        Assert.Equal(2, _handler.RequestCount);
        Assert.Equal(LlmStreamNotice.TextToolProtocolFallback, chunks[0].Notice);
        Assert.Contains("<tool_call>", chunks[1].ContentDelta);

        var fallback = Body(1);
        Assert.False(fallback.TryGetProperty("tools", out _));
        Assert.False(fallback.TryGetProperty("stream_options", out _));
        Assert.Contains("## Tool Calling Format", fallback.GetProperty("messages")[0].GetProperty("content").GetString());
    }

    [Theory]
    [InlineData("[{\"error\":{\"code\":400,\"message\":\"Function call is missing a thought_signature in functionCall parts.\",\"status\":\"INVALID_ARGUMENT\"}}]")]
    [InlineData("{\"error\":{\"message\":\"max_tokens is too large\"}}")]
    public async Task Other400_DoesNotFallBack_AndThrowsBadRequest(string body)
    {
        _handler.EnqueueStatus(400, body);

        var error = await Assert.ThrowsAsync<LlmApiException>(
            () => CollectAsync(Client().StreamChatAsync(Request(GeminiBaseUrl, "gemini-3.5-flash"))));

        Assert.Equal(LlmErrorKind.BadRequest, error.Kind);
        Assert.Equal(body, error.ProviderMessage);
        Assert.Equal(1, _handler.RequestCount);
    }

    [Fact]
    public async Task StreamOptionsRejection_StillRetriesWithoutStreamOptions_KeepingNativeTools()
    {
        _handler
            .EnqueueStatus(400, "{\"error\":\"Unsupported parameter: stream_options\"}")
            .EnqueueOpenAiText("ok");

        var chunks = await CollectAsync(Client().StreamChatAsync(Request("http://localhost:1234/v1", "local-model")));

        Assert.Equal(2, _handler.RequestCount);
        Assert.DoesNotContain(chunks, c => c.Notice is not null);
        Assert.True(Body(0).TryGetProperty("stream_options", out _));
        var retry = Body(1);
        Assert.False(retry.TryGetProperty("stream_options", out _));
        Assert.Equal(2, retry.GetProperty("tools").GetArrayLength());
        Assert.Equal("local-model", retry.GetProperty("model").GetString());
        // Non-Gemini servers get the tool schemas exactly as declared.
        Assert.Contains("\"properties\":{}", _handler.RequestBodies[1]);
    }

    [Fact]
    public async Task TextProtocolNotice_IsEmittedOncePerSession()
    {
        using var host = new AgentTestHost();
        var streamer = host.Get<LlmTurnStreamer>();
        var state = await host.CreateStateAsync(sessionId: "sess-notice");
        var other = await host.CreateStateAsync(sessionId: "sess-other");

        async Task<List<AgentStreamEvent>> CallAsync(AgentTurnState s)
        {
            host.Llm.EnqueueChunks(
                new LlmStreamChunk(Notice: LlmStreamNotice.TextToolProtocolFallback),
                new LlmStreamChunk(ContentDelta: "ok"));
            return await AgentTestHost.CollectAsync(streamer.StreamAsync(s, new LlmTurnResult()));
        }

        var first = await CallAsync(state);
        Assert.Equal("notice delta", AgentTestHost.Types(first));
        Assert.Equal("Bu model yerel araç çağrısını desteklemiyor, metin protokolü kullanılıyor.", first[0].Text);
        Assert.Equal("delta", AgentTestHost.Types(await CallAsync(state)));
        Assert.Equal("notice delta", AgentTestHost.Types(await CallAsync(other)));
    }

    // ---- model discovery and timeout -----------------------------------------------------------------

    [Fact]
    public async Task ModelDiscovery_StoresGeminiIdsWithoutTheModelsPrefix()
    {
        _handler.EnqueueStatus(200,
            "{\"object\":\"list\",\"data\":[{\"id\":\"models/gemini-3.5-flash\"},{\"id\":\"models/gemini-embedding-001\"},{\"id\":\"gemini-x\"}]}");

        var models = await Client().DiscoverModelsAsync(
            new LlmProviderConfig { Id = "g", Kind = LlmProviderKind.OpenAiCompatible, BaseUrl = GeminiBaseUrl }, string.Empty);

        Assert.Equal(["gemini-3.5-flash", "gemini-x"], models.Select(m => m.Id));
        Assert.Equal(["gemini-3.5-flash", "gemini-x"], models.Select(m => m.DisplayName));
    }

    [Fact]
    public async Task UnresponsiveProvider_FailsWithNoResponse_AfterTheFirstByteTimeout_WithoutRetrying()
    {
        _handler.EnqueueResponse(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        });

        var started = System.Diagnostics.Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<LlmApiException>(() => CollectAsync(
            Client(firstByteTimeout: TimeSpan.FromMilliseconds(150)).StreamChatAsync(Request(GeminiBaseUrl, "gemini-3.5-flash"))));

        Assert.Equal(LlmErrorKind.NoResponse, error.Kind);
        Assert.Null(error.StatusCode);
        Assert.False(error.IsRetryable);
        Assert.Contains("first-byte timeout", error.ProviderMessage);
        Assert.Equal(1, _handler.RequestCount);
        Assert.Empty(_wait.Delays);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(10), $"took {started.Elapsed}");
        Assert.Equal(TimeSpan.FromSeconds(120), OpenAiCompatibleLlmClient.DefaultFirstByteTimeout);
    }

    [Fact]
    public async Task CallerCancellation_IsNotReportedAsATimeout()
    {
        using var cts = new CancellationTokenSource();
        _handler.EnqueueResponse(async (_, ct) =>
        {
            cts.Cancel();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CollectAsync(
            Client(firstByteTimeout: TimeSpan.FromSeconds(30)).StreamChatAsync(Request(GeminiBaseUrl, "gemini-x"), cts.Token)));
    }
}
