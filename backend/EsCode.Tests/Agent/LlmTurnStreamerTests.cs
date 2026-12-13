using EsCode.Application.Models;
using EsCode.Application.Services.Agent;

namespace EsCode.Tests.Agent;

public sealed class LlmTurnStreamerTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private LlmTurnStreamer Streamer => _host.Get<LlmTurnStreamer>();

    [Fact]
    public async Task Stream_EmitsReasoningAndDeltas_StripsPlanMarkers_AndCountsTokens()
    {
        var state = await _host.CreateStateAsync();
        _host.Llm.EnqueueChunks(
            new LlmStreamChunk(ReasoningDelta: "thinking"),
            new LlmStreamChunk(ContentDelta: "Hello "),
            new LlmStreamChunk(ContentDelta: "[[PLAN_COMPLETE]]"),
            new LlmStreamChunk(ContentDelta: "world[[PLAN_READY]]", PromptTokens: 120, CompletionTokens: 30),
            new LlmStreamChunk(CompletedToolCall: new LlmToolCall("c1", "read_file", "{}")));
        var result = new LlmTurnResult();

        var events = await AgentTestHost.CollectAsync(Streamer.StreamAsync(state, result));

        Assert.Equal("reasoning delta delta", AgentTestHost.Types(events));
        Assert.Equal("Hello world", state.FullAssistantText.ToString());
        Assert.Equal("thinking", state.FullReasoningText.ToString());
        Assert.Equal("Hello [[PLAN_COMPLETE]]world[[PLAN_READY]]", result.Content); // raw content keeps the markers
        Assert.Equal("read_file", Assert.Single(result.ToolCalls).Name);
        Assert.Null(result.StreamError);
        Assert.Equal(120, state.TotalPromptTokens);
        Assert.Equal(30, state.TotalCompletionTokens);
        Assert.NotNull(Assert.Single(_host.Llm.Requests).Tools);
    }

    [Fact]
    public async Task Stream_CapturesProviderErrors_InsteadOfThrowing()
    {
        var state = await _host.CreateStateAsync();
        _host.Llm.EnqueueFailure(new HttpRequestException("LLM API Error (429): quota"));
        var result = new LlmTurnResult();

        var events = await AgentTestHost.CollectAsync(Streamer.StreamAsync(state, result));

        Assert.Empty(events);
        Assert.Equal("LLM API Error (429): quota", result.StreamError);
        Assert.False(state.WasCancelled);
        Assert.True(state.TotalPromptTokens > 0); // estimated when the provider reported no usage
    }

    [Fact]
    public async Task Stream_HidesTextProtocolToolCalls_ButKeepsThemInTheRawContent()
    {
        var state = await _host.CreateStateAsync();
        _host.Llm.EnqueueChunks(
            new LlmStreamChunk(ContentDelta: "Reading. <tool_"),
            new LlmStreamChunk(ContentDelta: "call>{\"name\": \"read_file\", \"arguments\": {}}</tool_call> Done <"));
        var result = new LlmTurnResult();

        var events = await AgentTestHost.CollectAsync(Streamer.StreamAsync(state, result));

        Assert.All(events, e => Assert.Equal("delta", e.Type));
        Assert.Equal("Reading.  Done <", string.Concat(events.Select(e => e.Text)));
        Assert.Equal("Reading.  Done <", state.FullAssistantText.ToString());
        Assert.Contains("<tool_call>{\"name\": \"read_file\"", result.Content);
    }

    [Fact]
    public async Task Stream_ForwardsRetryNoticesAsRetryingEvents_AndTypesProviderErrors()
    {
        var state = await _host.CreateStateAsync();
        _host.Llm.EnqueueChunks(
            new LlmStreamChunk(Retry: new LlmRetryNotice(2, 4, 1, LlmErrorKind.Overloaded)),
            new LlmStreamChunk(ContentDelta: "ok"));
        var result = new LlmTurnResult();

        var events = await AgentTestHost.CollectAsync(Streamer.StreamAsync(state, result));

        Assert.Equal("retrying delta", AgentTestHost.Types(events));
        Assert.Equal(new AgentRetryInfo(2, 4, 1, "Overloaded"), events[0].Retry);
        Assert.Equal("ok", state.FullAssistantText.ToString());

        _host.Llm.EnqueueFailure(new LlmApiException(LlmErrorKind.Auth, 401, "{\"error\":\"bad key\"}"));
        var failed = new LlmTurnResult();
        await AgentTestHost.CollectAsync(Streamer.StreamAsync(state, failed));

        Assert.Equal("Auth", failed.Error!.Kind);
        Assert.DoesNotContain("bad key", failed.Error.UserMessage);
        Assert.Contains("bad key", failed.Error.Detail);
    }

    [Fact]
    public async Task Stream_TurnsCancellationIntoAFlag()
    {
        var state = await _host.CreateStateAsync();
        _host.Llm.EnqueueFailure(new OperationCanceledException());
        var result = new LlmTurnResult();

        await AgentTestHost.CollectAsync(Streamer.StreamAsync(state, result));

        Assert.True(state.WasCancelled);
        Assert.Null(result.StreamError);
    }

    [Fact]
    public async Task BudgetWrapUp_RunsOnlyWhenBudgetIsExhausted_AndNotAfterALoopGuardStop()
    {
        var idle = await _host.CreateStateAsync();
        Assert.Empty(await AgentTestHost.CollectAsync(Streamer.StreamBudgetWrapUpAsync(idle)));

        var stuck = await _host.CreateStateAsync();
        stuck.BudgetExhausted = true;
        stuck.StoppedByLoopGuard = true;
        Assert.Empty(await AgentTestHost.CollectAsync(Streamer.StreamBudgetWrapUpAsync(stuck)));
        Assert.Empty(_host.Llm.Requests);

        var exhausted = await _host.CreateStateAsync();
        exhausted.BudgetExhausted = true;
        _host.Llm.EnqueueText("Two files done, tests remain.");

        var events = await AgentTestHost.CollectAsync(Streamer.StreamBudgetWrapUpAsync(exhausted));

        Assert.Equal("delta delta", AgentTestHost.Types(events));
        Assert.Equal("Two files done, tests remain.", events[0].Text);
        Assert.Contains("Maksimum güvenlik tur sınırına ulaşıldı", events[1].Text);
        var request = Assert.Single(_host.Llm.Requests);
        Assert.Null(request.Tools);
        Assert.Equal(768, request.MaxTokens);
        Assert.StartsWith("MAXIMUM SAFETY ROUND CEILING REACHED", request.Messages[^1].Content);
    }

    public void Dispose() => _host.Dispose();
}
