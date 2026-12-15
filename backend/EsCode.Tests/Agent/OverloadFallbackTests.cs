using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent;

/// <summary>A provider that stays overloaded hands the call to its fallback model once, if one is configured.</summary>
public sealed class OverloadFallbackTests : IDisposable
{
    private readonly AgentTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static LlmApiException Overloaded() =>
        new(LlmErrorKind.Overloaded, 503, "{\"error\":{\"message\":\"high demand\"}}", attempts: 4);

    private async Task SetFallbackAsync(string? fallback)
    {
        var settings = _host.Get<ISettingsService>();
        var provider = (await settings.GetProviderAsync("local-lmstudio"))!;
        provider.FallbackModel = fallback;
        await settings.SaveProviderAsync(provider, null);
    }

    [Fact]
    public async Task OverloadedAfterRetries_RetriesOnceWithTheFallback_AndAnnouncesIt()
    {
        await SetFallbackAsync("small-model");
        var state = await _host.CreateStateAsync();
        _host.Llm.EnqueueFailure(Overloaded());
        _host.Llm.EnqueueText("answer from the fallback");
        var result = new LlmTurnResult();

        var events = await AgentTestHost.CollectAsync(_host.Get<LlmTurnStreamer>().StreamAsync(state, result));

        Assert.Equal("notice delta", AgentTestHost.Types(events));
        Assert.Equal("mock-model yoğun; small-model ile devam edildi.", events[0].Text);
        Assert.Null(result.Error);
        Assert.Equal(["mock-model", "small-model"], _host.Llm.Requests.Select(r => r.ModelId));
        Assert.Equal("small-model", state.ModelId);
        Assert.True(state.UsedOverloadFallback);
        Assert.Equal("answer from the fallback", result.Content);
    }

    [Fact]
    public async Task WithoutAFallback_TheOverloadEndsTheCallAsBefore()
    {
        await SetFallbackAsync(null);
        var state = await _host.CreateStateAsync();
        _host.Llm.EnqueueFailure(Overloaded());
        var result = new LlmTurnResult();

        var events = await AgentTestHost.CollectAsync(_host.Get<LlmTurnStreamer>().StreamAsync(state, result));

        Assert.Empty(events);
        Assert.Equal("Overloaded", result.Error!.Kind);
        Assert.Single(_host.Llm.Requests);
    }

    [Fact]
    public async Task TheFallbackIsTriedOnlyOnce_AndNeverForOtherErrorsOrTheSameModel()
    {
        await SetFallbackAsync("small-model");
        var state = await _host.CreateStateAsync();
        _host.Llm.EnqueueFailure(Overloaded());
        _host.Llm.EnqueueFailure(Overloaded());
        var result = new LlmTurnResult();

        await AgentTestHost.CollectAsync(_host.Get<LlmTurnStreamer>().StreamAsync(state, result));

        Assert.Equal(2, _host.Llm.Requests.Count);
        Assert.Equal("Overloaded", result.Error!.Kind);

        var authState = await _host.CreateStateAsync();
        _host.Llm.EnqueueFailure(new LlmApiException(LlmErrorKind.Auth, 401, "bad key"));
        var authResult = new LlmTurnResult();
        await AgentTestHost.CollectAsync(_host.Get<LlmTurnStreamer>().StreamAsync(authState, authResult));
        Assert.Equal("Auth", authResult.Error!.Kind);
        Assert.Equal(3, _host.Llm.Requests.Count);

        await SetFallbackAsync("mock-model");
        var sameState = await _host.CreateStateAsync();
        _host.Llm.EnqueueFailure(Overloaded());
        var sameResult = new LlmTurnResult();
        await AgentTestHost.CollectAsync(_host.Get<LlmTurnStreamer>().StreamAsync(sameState, sameResult));
        Assert.Equal("Overloaded", sameResult.Error!.Kind);
        Assert.Equal(4, _host.Llm.Requests.Count);
    }

    [Fact]
    public async Task AFullTurn_StoresTheAnswerUnderTheModelThatAnswered()
    {
        await SetFallbackAsync("small-model");
        _host.Llm.EnqueueFailure(Overloaded());
        _host.Llm.EnqueueText("EsCode is an IDE.");

        var events = await AgentTestHost.CollectAsync(_host.Get<IAgentOrchestrator>().RunChatTurnAsync(
            new ChatTurnRequest("sess-fallback", "What is EsCode?", "ask", "local-lmstudio", "mock-model", _host.Workspace)));

        Assert.Contains(events, e => e.Type == "notice" && e.Text == "mock-model yoğun; small-model ile devam edildi.");
        Assert.DoesNotContain(events, e => e.Type == "error");
        var session = await _host.Get<IChatRepository>().GetSessionAsync("sess-fallback");
        var answer = session!.Messages.Last(m => m.Role == "assistant");
        Assert.Equal("small-model", answer.ModelId);
        Assert.Equal("mock-model", session.ModelId); // the next turn tries the chosen model again
    }
}
