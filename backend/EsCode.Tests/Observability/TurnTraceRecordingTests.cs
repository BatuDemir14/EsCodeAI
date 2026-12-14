using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Models.Observability;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Observability;

/// <summary>What a scripted turn leaves in its trace (issue #59): model calls, retries, tool decisions, the context breakdown.</summary>
public sealed class TurnTraceRecordingTests
{
    private static ChatTurnRequest Request(AgentTestHost host, string sessionId, string prompt, string mode) =>
        new(sessionId, prompt, mode, "local-lmstudio", "mock-model", host.Workspace);

    private static async Task<(List<AgentStreamEvent> Events, TurnTraceRecord Trace)> RunAsync(AgentTestHost host, ChatTurnRequest request)
    {
        var events = await AgentTestHost.CollectAsync(host.Get<IAgentOrchestrator>().RunChatTurnAsync(request));
        await host.Get<ITurnTraceSink>().FlushAsync();
        var trace = Assert.Single(await host.Get<ITurnTraceRepository>().GetBySessionAsync(request.SessionId));
        return (events, trace);
    }

    [Fact]
    public async Task MultiToolTurn_WithRetryAndDeniedTool_RecordsCallsDecisionsAndStop()
    {
        using var host = new AgentTestHost();
        host.WriteFile("notes.txt", "first note");
        host.Llm.EnqueueChunks(
            new LlmStreamChunk(Retry: new LlmRetryNotice(2, 3, 0.5, LlmErrorKind.RateLimit)),
            new LlmStreamChunk(CompletedToolCall: new LlmToolCall("c1", "list_directory", "{\"path\":\".\"}")),
            new LlmStreamChunk(CompletedToolCall: new LlmToolCall("c2", "read_file", "{\"path\":\"notes.txt\"}"), PromptTokens: 900, CompletionTokens: 40, CacheReadTokens: 300));
        host.Llm.EnqueueToolCalls(("write_file", "{\"path\":\"out.txt\",\"content\":\"x\"}"));
        host.Llm.EnqueueText("notes.txt holds one note; I cannot write files in Ask mode, so nothing was changed.");

        var (events, trace) = await RunAsync(host, Request(host, "sess-trace", "What is in notes.txt?", "ask"));

        Assert.Equal("done", events[^1].Type);
        Assert.Equal("completed", trace.Outcome);
        var session = await host.Get<IChatRepository>().GetSessionAsync("sess-trace");
        Assert.Equal(session!.Messages.Single(m => m.Role == "assistant").Id, trace.AssistantMessageId);
        Assert.Equal(session.Messages.Single(m => m.Role == "user").Id, trace.UserMessageId);

        Assert.True(trace.ModelCalls.Count >= 3);
        var first = trace.ModelCalls[0];
        Assert.Equal("tool_loop", first.Kind);
        Assert.Equal("mock-model", first.ModelId);
        Assert.Equal("tool_calls", first.Outcome);
        Assert.Equal(2, first.ToolCallsRequested);
        var retry = Assert.Single(first.Retries);
        Assert.Equal(("RateLimit", 2), (retry.ErrorKind, retry.Attempt));
        Assert.Equal((900, 40, 300), (first.PromptTokens, first.CompletionTokens, first.CacheReadTokens));
        Assert.False(first.TokensEstimated);
        Assert.NotNull(first.FirstByteMs);
        Assert.Equal("text", trace.ModelCalls[2].Outcome);

        Assert.Collection(trace.ToolCalls,
            t => Assert.Equal(("list_directory", "ok", "allowed", (string?)null, 0), (t.Name, t.Outcome, t.Decision, t.DecidedBy, t.ModelCallIndex)),
            t => Assert.Equal(("read_file", "ok", "allowed", (string?)null, 0), (t.Name, t.Outcome, t.Decision, t.DecidedBy, t.ModelCallIndex)),
            t => Assert.Equal(("write_file", "denied", "denied", ToolDecisionSources.ModePolicy, 1), (t.Name, t.Outcome, t.Decision, t.DecidedBy, t.ModelCallIndex)));
        Assert.Contains("notes.txt", trace.ToolCalls[1].ArgumentsPreview);
        Assert.Contains(trace.Events, e => e.Type == "checkpoint");

        // Totals match what the turn reported to the app.
        var usage = events.Single(e => e.Type == "usage");
        Assert.Equal((usage.PromptTokens, usage.CompletionTokens), (trace.PromptTokens, trace.CompletionTokens));
        Assert.Equal(trace.ModelCalls.Where(c => c.Kind == "tool_loop").Sum(c => c.PromptTokens), trace.PromptTokens);
    }

    [Fact]
    public async Task ContextBreakdown_AddsUpToTheReportedInputTokens_AndSplitsCacheableFromPerTurn()
    {
        using var host = new AgentTestHost();
        host.WriteFile("notes.txt", "first note");
        host.Llm.EnqueueChunks(new LlmStreamChunk(CompletedToolCall: new LlmToolCall("c1", "read_file", "{\"path\":\"notes.txt\"}"), PromptTokens: 1234, CompletionTokens: 20));
        host.Llm.EnqueueChunks(new LlmStreamChunk(ContentDelta: "The file holds a single note.", PromptTokens: 1321, CompletionTokens: 9));

        var (_, trace) = await RunAsync(host, Request(host, "sess-ctx", "Read notes.txt", "ask"));

        var first = trace.ModelCalls[0].Context!;
        Assert.Equal(1234, first.ReportedTokens);
        Assert.Equal(1234, first.TotalTokens);
        Assert.Equal(first.TotalTokens, first.Components.Sum(c => c.Tokens));
        Assert.Equal(first.TotalTokens, first.CacheableTokens + first.PerTurnTokens);
        Assert.Contains(first.Components, c => c is { Key: ContextComponentKeys.SystemPrompt, Cacheable: true });
        Assert.Contains(first.Components, c => c is { Key: ContextComponentKeys.ToolDefinitions, Cacheable: true });
        Assert.Contains(first.Components, c => c is { Key: ContextComponentKeys.CurrentMessage, Cacheable: false });
        Assert.DoesNotContain(first.Components, c => c.Key == ContextComponentKeys.ToolResults);
        Assert.True(first.ContextLimitTokens > 0);
        Assert.True(first.Hashes.ContainsKey("system_stable"));

        var second = trace.ModelCalls[1].Context!;
        Assert.Equal(1321, second.TotalTokens);
        Assert.Contains(second.Components, c => c is { Key: ContextComponentKeys.ToolResults, Cacheable: false });
        Assert.Equal(first.Hashes["system_stable"], second.Hashes["system_stable"]);
    }

    [Fact]
    public async Task ContextBreakdown_WithoutProviderUsage_MatchesTheRequestEstimateWithinTolerance()
    {
        using var host = new AgentTestHost();
        host.Llm.EnqueueChunks(new LlmStreamChunk(ContentDelta: "A short answer without any usage numbers from the provider."));

        var (_, trace) = await RunAsync(host, Request(host, "sess-est", "Explain the project layout in one sentence.", "ask"));

        var call = trace.ModelCalls[0];
        Assert.True(call.TokensEstimated);
        var context = call.Context!;
        Assert.Null(context.ReportedTokens);
        int toolTokens = context.Components.Where(c => c.Key == ContextComponentKeys.ToolDefinitions).Sum(c => c.Tokens);
        // The request estimate of the agent counts the messages only; the breakdown adds the tool definitions.
        int messagesOnly = context.TotalTokens - toolTokens;
        Assert.InRange(messagesOnly, call.PromptTokens * 0.97, call.PromptTokens * 1.03);
    }

    [Fact]
    public async Task FullRequestText_IsStoredOnlyWhenTheSettingIsOn()
    {
        using var host = new AgentTestHost();
        host.Llm.EnqueueText("Answer one.");
        var (_, off) = await RunAsync(host, Request(host, "sess-off", "marker-prompt-off", "ask"));
        Assert.False(off.RequestTextStored);
        Assert.Empty(await host.Get<ITurnTraceRepository>().GetRequestTextsAsync(off.Id));
        Assert.DoesNotContain("marker-prompt-off", System.Text.Json.JsonSerializer.Serialize(off));

        var settingsService = host.Get<ISettingsService>();
        var settings = await settingsService.GetSettingsAsync();
        settings.TraceStoreFullRequests = true;
        await settingsService.SaveSettingsAsync(settings);
        host.Llm.EnqueueText("Answer two.");
        var (_, on) = await RunAsync(host, Request(host, "sess-on", "marker-prompt-on", "ask"));

        Assert.True(on.RequestTextStored);
        var texts = await host.Get<ITurnTraceRepository>().GetRequestTextsAsync(on.Id);
        Assert.Contains("marker-prompt-on", Assert.Single(texts).Text);
    }

    [Fact]
    public async Task StreamError_IsTracedWithItsKind()
    {
        using var host = new AgentTestHost();
        host.Llm.EnqueueFailure(new HttpRequestException("connection refused"));

        var (events, trace) = await RunAsync(host, Request(host, "sess-err", "Hello", "ask"));

        Assert.Equal("error", events[^1].Type);
        Assert.Equal("error", trace.Outcome);
        Assert.Equal(events[^1].Error!.Kind, trace.ErrorKind);
        var call = Assert.Single(trace.ModelCalls);
        Assert.Equal("error", call.Outcome);
        Assert.Equal(events[^1].Error!.Kind, call.ErrorKind);
    }
}
