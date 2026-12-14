using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Llm;

/// <summary>
/// Prompt caching of the Anthropic client over a scripted <see cref="FakeLlmHttpHandler"/>: where
/// <c>cache_control</c> lands in the request body, that the cached system block is byte-identical across
/// turns, and that the cache usage fields reach the <c>usage</c> event. No live endpoint is involved, so these
/// tests pin the request shape; they cannot show that Anthropic actually served a cache hit.
/// </summary>
public sealed class AnthropicPromptCachingTests : IDisposable
{
    private readonly FakeLlmHttpHandler _handler = new();
    private readonly RecordingWait _wait = new();

    public void Dispose() => _handler.Dispose();

    private AnthropicLlmClient Client() => new(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync));

    private static List<LlmToolDefinition> Tools() =>
    [
        new("read_file", "Reads a file", new { type = "object", properties = new { path = new { type = "string" } } }),
        new("list_directory", "Lists a directory", new { type = "object", properties = new { } }),
        new("git_status", "Shows git status", new { type = "object", properties = new { } })
    ];

    private static LlmCompletionRequest Request(List<LlmChatMessage> messages, List<LlmToolDefinition>? tools = null) => new(
        new LlmProviderConfig { Id = "anthropic", Kind = LlmProviderKind.Anthropic, BaseUrl = "https://anthropic.test" },
        string.Empty,
        "claude-sonnet-4-6",
        messages,
        tools);

    private async Task<JsonElement> SendAsync(LlmCompletionRequest request)
    {
        _handler.EnqueueSse(AnthropicSse.Text("ok"));
        await foreach (var _ in Client().StreamChatAsync(request)) { }
        return JsonDocument.Parse(_handler.RequestBodies[^1]).RootElement.Clone();
    }

    private static bool HasCacheControl(JsonElement block) =>
        block.ValueKind == JsonValueKind.Object &&
        block.TryGetProperty("cache_control", out var cc) &&
        cc.GetRawText() == "{\"type\":\"ephemeral\"}";

    private static int CountCacheControl(string body) => body.Split("\"cache_control\"").Length - 1;

    [Fact]
    public async Task CacheControl_IsOnTheLastTool_TheStableSystemBlock_TheLastHistoryMessage_AndTheLastMessage()
    {
        const string stable = "MODE INSTRUCTIONS + RULES (never changes)\n";
        const string perTurn = "## Activated Skills\nper-turn text";
        var body = await SendAsync(Request(
            [
                new LlmChatMessage("system", stable + perTurn, CacheablePrefixLength: stable.Length),
                new LlmChatMessage("system", "[Earlier conversation summary: 3 older message(s) compacted.]"),
                new LlmChatMessage("user", "first question"),
                new LlmChatMessage("assistant", "first answer", CacheBreakpoint: true),
                new LlmChatMessage("user", "<workspace_context>open file</workspace_context>\nsecond question"),
                new LlmChatMessage("assistant", "Let me look.", ToolCalls: [new LlmToolCall("toolu_1", "read_file", "{\"path\":\"a.ts\"}")]),
                new LlmChatMessage("tool", "file body", ToolCallId: "toolu_1", Name: "read_file")
            ],
            Tools()));

        // tools: only the last definition carries the breakpoint (it caches all of them).
        var tools = body.GetProperty("tools").EnumerateArray().ToList();
        Assert.Equal([false, false, true], tools.Select(HasCacheControl).ToArray());

        // system: [stable + cache_control] [per-turn] [summary]; only the stable block is cached.
        var system = body.GetProperty("system").EnumerateArray().ToList();
        Assert.Equal(3, system.Count);
        Assert.Equal(stable, system[0].GetProperty("text").GetString());
        Assert.Equal(perTurn, system[1].GetProperty("text").GetString());
        Assert.Equal([true, false, false], system.Select(HasCacheControl).ToArray());

        // messages: breakpoint on the last block of the last prior-history message and of the last message.
        var messages = body.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(5, messages.Count);
        bool[] marked = messages.Select(m => HasCacheControl(m.GetProperty("content").EnumerateArray().Last())).ToArray();
        Assert.Equal([false, true, false, false, true], marked);
        Assert.Equal("tool_result", messages[4].GetProperty("content")[0].GetProperty("type").GetString());
        Assert.Equal("tool_use", messages[3].GetProperty("content")[1].GetProperty("type").GetString());

        Assert.Equal(4, CountCacheControl(_handler.RequestBodies[^1])); // Anthropic allows at most four
    }

    [Fact]
    public async Task NeverMoreThanFourBreakpoints_TheNewestMessageBreakpointsWin()
    {
        var messages = new List<LlmChatMessage> { new("system", "STABLE", CacheablePrefixLength: 6) };
        for (int i = 0; i < 6; i++)
        {
            messages.Add(new LlmChatMessage("user", $"q{i}", CacheBreakpoint: true));
            messages.Add(new LlmChatMessage("assistant", $"a{i}", CacheBreakpoint: true));
        }

        var body = await SendAsync(Request(messages, Tools()));

        Assert.Equal(4, CountCacheControl(_handler.RequestBodies[^1]));
        var sent = body.GetProperty("messages").EnumerateArray().ToList();
        bool[] marked = sent.Select(m => HasCacheControl(m.GetProperty("content")[0])).ToArray();
        Assert.Equal(2, marked.Count(x => x));
        Assert.True(marked[^1] && marked[^2]);
    }

    [Fact]
    public async Task RequestThatDidNotOptIn_GetsNoMessageOrSystemBreakpoints()
    {
        var body = await SendAsync(Request([new LlmChatMessage("system", "You write commit messages."), new LlmChatMessage("user", "diff...")]));

        Assert.Equal(0, CountCacheControl(_handler.RequestBodies[^1]));
        Assert.Equal("You write commit messages.", body.GetProperty("system")[0].GetProperty("text").GetString());
        Assert.False(body.TryGetProperty("tools", out _));
    }

    [Fact]
    public async Task Usage_CacheFieldsAreReported_AndPromptTokensCountTheWholeInput()
    {
        _handler.EnqueueSse(AnthropicSse.Text("cached answer", inputTokens: 20, outputTokens: 12, cacheRead: 1800, cacheCreation: 248));

        var chunks = new List<LlmStreamChunk>();
        await foreach (var chunk in Client().StreamChatAsync(Request([new LlmChatMessage("user", "hi")]))) chunks.Add(chunk);

        var usage = Assert.Single(chunks, c => c.PromptTokens.HasValue);
        Assert.Equal(20 + 1800 + 248, usage.PromptTokens);
        Assert.Equal(12, usage.CompletionTokens);
        Assert.Equal(1800, usage.CacheReadTokens);
        Assert.Equal(248, usage.CacheCreationTokens);
    }

    [Fact]
    public async Task TwoConsecutiveTurns_SendAByteIdenticalCachedSystemBlock_AndTheUsageEventCarriesCacheTokensAndCost()
    {
        using var host = new AgentTestHost(llmClient: Client());
        host.WriteFile("AGENTS.md", "PROJECT-RULE: every public function needs a unit test.");
        var orchestrator = host.Get<IAgentOrchestrator>();
        var sessionId = "sess-" + Guid.NewGuid().ToString("N")[..8];

        _handler.EnqueueSse(AnthropicSse.Text("First answer.", inputTokens: 30, outputTokens: 10, cacheRead: 0, cacheCreation: 2000));
        await AgentTestHost.CollectAsync(orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            sessionId, "What does alpha.ts export?", "ask", "cloud-anthropic", "claude-sonnet-4-5", host.Workspace,
            ActiveFilePath: "alpha.ts", ActiveFileContent: "export const ALPHA_ONLY = 1;", SelectedCode: "ALPHA_ONLY")));

        _handler.EnqueueSse(AnthropicSse.Text("Second answer.", inputTokens: 40, outputTokens: 20, cacheRead: 2000, cacheCreation: 100));
        var secondTurn = await AgentTestHost.CollectAsync(orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            sessionId, "And what about beta.ts?", "ask", "cloud-anthropic", "claude-sonnet-4-5", host.Workspace,
            ActiveFilePath: "beta.ts", ActiveFileContent: "export const BETA_ONLY = 2;", SelectedCode: "BETA_ONLY")));

        Assert.Equal(2, _handler.RequestCount);
        using var first = JsonDocument.Parse(_handler.RequestBodies[0]);
        using var second = JsonDocument.Parse(_handler.RequestBodies[1]);
        var firstSystem = first.RootElement.GetProperty("system")[0];
        var secondSystem = second.RootElement.GetProperty("system")[0];

        // The cached system block is the same bytes on both turns although file, selection and prompt changed.
        Assert.True(HasCacheControl(firstSystem));
        Assert.Equal(firstSystem.GetRawText(), secondSystem.GetRawText());
        Assert.Contains("PROJECT-RULE: every public function needs a unit test.", firstSystem.GetProperty("text").GetString());
        Assert.Equal(first.RootElement.GetProperty("tools").GetRawText(), second.RootElement.GetProperty("tools").GetRawText());

        // Per-turn context never enters the system prompt; it travels in the last user message.
        Assert.DoesNotContain("ALPHA_ONLY", first.RootElement.GetProperty("system").GetRawText());
        Assert.DoesNotContain("BETA_ONLY", second.RootElement.GetProperty("system").GetRawText());
        var secondMessages = second.RootElement.GetProperty("messages").EnumerateArray().ToList();
        Assert.Contains("BETA_ONLY", secondMessages[^1].GetRawText());

        // Turn 2 replays turn 1 as history; its last message closes a cached prefix, and so does the final message.
        Assert.Equal(3, secondMessages.Count);
        Assert.Equal("First answer.", secondMessages[1].GetProperty("content")[0].GetProperty("text").GetString());
        Assert.True(HasCacheControl(secondMessages[1].GetProperty("content")[0]));
        Assert.True(HasCacheControl(secondMessages[2].GetProperty("content")[0]));
        Assert.True(CountCacheControl(_handler.RequestBodies[1]) <= 4);

        // The scripted second response reports a cache read; it must reach the usage event and the stored message.
        var usage = Assert.Single(secondTurn, e => e.Type == "usage");
        Assert.Equal(2000, usage.CacheReadTokens);
        Assert.True(usage.CacheReadTokens > 0);
        Assert.Equal(100, usage.CacheCreationTokens);
        Assert.Equal(40 + 2000 + 100, usage.PromptTokens);
        Assert.Equal(20, usage.CompletionTokens);
        // claude-sonnet-4-5 list price: 40*3 + 2000*0.30 + 100*3.75 + 20*15 = 1395 / 1e6
        Assert.Equal(0.001395m, usage.EstimatedCostUsd);

        var session = await host.Get<IChatRepository>().GetSessionAsync(sessionId);
        var stored = session!.Messages.Last(m => m.Role == "assistant");
        Assert.Equal(2000, stored.CacheReadTokens);
        Assert.Equal(0.001395m, stored.EstimatedCostUsd);
    }

    [Fact]
    public async Task ModelWithoutAKnownPrice_ReportsTokensButNoCost()
    {
        using var host = new AgentTestHost(llmClient: Client());
        _handler.EnqueueSse(AnthropicSse.Text("Answer.", inputTokens: 30, outputTokens: 10));

        var events = await AgentTestHost.CollectAsync(host.Get<IAgentOrchestrator>().RunChatTurnAsync(new ChatTurnRequest(
            "sess-" + Guid.NewGuid().ToString("N")[..8], "Hi", "ask", "local-lmstudio", "mock-model", host.Workspace)));

        var usage = Assert.Single(events, e => e.Type == "usage");
        Assert.Equal(30, usage.PromptTokens);
        Assert.Equal(10, usage.CompletionTokens);
        Assert.Null(usage.EstimatedCostUsd);
    }
}
