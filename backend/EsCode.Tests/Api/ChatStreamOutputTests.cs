using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Agent;
using EsCode.Tests.Llm;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Api;

/// <summary>
/// End to end through the real HTTP API: what the chat panel receives over SSE and what
/// <c>GET /api/chat/sessions/{id}</c> returns must never contain the internal text tool protocol or raw provider JSON.
/// </summary>
public sealed class ChatStreamOutputTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly EsCodeApiFactory _factory;
    private readonly string _workspace;

    public ChatStreamOutputTests(EsCodeApiFactory factory)
    {
        _factory = factory;
        _workspace = Path.Combine(Path.GetTempPath(), "EsCodeChatStream_" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(_workspace);
        File.WriteAllText(Path.Combine(_workspace, "notes.txt"), "first note");
    }

    [Fact]
    public async Task TextProtocolToolCalls_NeverReachDeltaEventsOrThePersistedMessage()
    {
        var llm = new AgentTestHost.ScriptedLlm();
        // Call 1: prose, then a tool call whose tags are split across chunk boundaries.
        llm.EnqueueChunks(
            new LlmStreamChunk(ContentDelta: "Let me look. <tool_"),
            new LlmStreamChunk(ContentDelta: "call>{\"name\": \"read_file\", \"argum"),
            new LlmStreamChunk(ContentDelta: "ents\": {\"path\": \"notes.txt\"}}</tool"),
            new LlmStreamChunk(ContentDelta: "_call>"));
        // Call 2: two calls back to back in one chunk.
        llm.EnqueueChunks(new LlmStreamChunk(ContentDelta:
            "<tool_call>{\"name\": \"read_file\", \"arguments\": {\"path\": \"notes.txt\"}}</tool_call>" +
            "<tool_call>{\"name\": \"list_directory\", \"arguments\": {\"path\": \".\"}}</tool_call>"));
        llm.EnqueueText("The file contains a single note.");

        using var client = ClientWith(llm);
        var sessionId = "sess-" + Guid.NewGuid().ToString("N")[..8];

        var events = await StreamTurnAsync(client, sessionId);

        var types = events.Select(e => e.GetProperty("type").GetString()).ToList();
        Assert.Equal(3, types.Count(t => t == "tool_start")); // the calls were still parsed from the raw content and executed
        Assert.Equal("done", types[^1]);
        Assert.DoesNotContain(events, e => e.GetRawText().Contains("<tool_call", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(events, e => e.GetRawText().Contains("tool_call>", StringComparison.OrdinalIgnoreCase));
        var streamedText = string.Concat(events
            .Where(e => e.GetProperty("type").GetString() == "delta")
            .Select(e => e.GetProperty("text").GetString()));
        Assert.Contains("Let me look.", streamedText);
        Assert.Contains("The file contains a single note.", streamedText);

        var sessionJson = await client.GetStringAsync($"/api/chat/sessions/{sessionId}");
        using var session = JsonDocument.Parse(sessionJson);
        var messages = session.RootElement.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(2, messages.Count);
        Assert.All(messages, m => Assert.DoesNotContain("<tool_call", m.GetProperty("content").GetString()!, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("The file contains a single note.", messages[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task ExhaustedRetries_SendTypedErrorEvent_AndNoRawProviderJsonOutsideDetail()
    {
        const string providerBody = "[{ \"error\": { \"code\": 429, \"status\": \"RESOURCE_EXHAUSTED\" } }]";
        var handler = new FakeLlmHttpHandler();
        for (var i = 0; i < 4; i++) handler.EnqueueStatus(429, providerBody);
        var wait = new RecordingWait();
        var llm = new OpenAiCompatibleLlmClient(new HttpClient(handler), new LlmRetryPolicy(wait.WaitAsync));

        using var client = ClientWith(llm);
        var sessionId = "sess-" + Guid.NewGuid().ToString("N")[..8];

        var events = await StreamTurnAsync(client, sessionId);

        var retrying = events.Where(e => e.GetProperty("type").GetString() == "retrying").ToList();
        Assert.Equal(3, retrying.Count);
        Assert.Equal(2, retrying[0].GetProperty("retry").GetProperty("attempt").GetInt32());
        Assert.Equal(4, retrying[0].GetProperty("retry").GetProperty("maxAttempts").GetInt32());
        Assert.Equal(1, retrying[0].GetProperty("retry").GetProperty("delaySeconds").GetDouble());
        Assert.Equal("RateLimit", retrying[0].GetProperty("retry").GetProperty("kind").GetString());

        var error = events[^1];
        Assert.Equal("error", error.GetProperty("type").GetString());
        var payload = error.GetProperty("error");
        Assert.Equal("RateLimit", payload.GetProperty("kind").GetString());
        Assert.Equal("Model sağlayıcısının istek limiti doldu. 4 kez denendi.", payload.GetProperty("userMessage").GetString());
        Assert.Contains("RESOURCE_EXHAUSTED", payload.GetProperty("detail").GetString());
        Assert.DoesNotContain("RESOURCE_EXHAUSTED", error.GetProperty("text").GetString());
        Assert.Equal(4, handler.RequestCount);
    }

    private HttpClient ClientWith(ILlmClient llm) => _factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILlmClient>(llm);
            services.AddSingleton<ILlmClientFactory>(new SingleClientFactory(llm));
        }))
        .CreateClient();

    private async Task<List<JsonElement>> StreamTurnAsync(HttpClient client, string sessionId)
    {
        using var response = await client.PostAsJsonAsync("/api/chat/stream", new
        {
            sessionId,
            userPrompt = "What is in notes.txt?",
            modeId = "ask",
            providerId = "local-lmstudio",
            modelId = "mock-model",
            workspacePath = _workspace
        });
        response.EnsureSuccessStatusCode();

        var events = new List<JsonElement>();
        foreach (var line in (await response.Content.ReadAsStringAsync()).Split('\n'))
        {
            if (!line.StartsWith("data: ", StringComparison.Ordinal)) continue;
            using var doc = JsonDocument.Parse(line["data: ".Length..]);
            events.Add(doc.RootElement.Clone());
        }
        return events;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class SingleClientFactory(ILlmClient client) : ILlmClientFactory
    {
        public ILlmClient CreateClient(LlmProviderKind kind) => client;
    }
}
