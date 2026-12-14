using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Observability;

/// <summary>Every attempt is its own model call in the trace, including one that gave way to the fallback model.</summary>
public sealed class OverloadFallbackTraceTests : IDisposable
{
    private readonly AgentTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task OverloadedAttempt_AndTheFallbackAttempt_AreRecordedSeparately()
    {
        var settings = _host.Get<ISettingsService>();
        var provider = (await settings.GetProviderAsync("local-lmstudio"))!;
        provider.FallbackModel = "small-model";
        await settings.SaveProviderAsync(provider, null);
        var state = await _host.CreateStateAsync();
        _host.Llm.EnqueueFailure(new LlmApiException(LlmErrorKind.Overloaded, 503, "{\"error\":{\"message\":\"busy\"}}", attempts: 4));
        _host.Llm.EnqueueText("answer from the fallback");

        await AgentTestHost.CollectAsync(_host.Get<LlmTurnStreamer>().StreamAsync(state, new LlmTurnResult()));

        var calls = state.Trace.ToRecord(state).ModelCalls;
        Assert.Equal(2, calls.Count);
        Assert.Equal(("mock-model", "error", "Overloaded"), (calls[0].ModelId, calls[0].Outcome, calls[0].ErrorKind));
        Assert.Contains("fallback_model:small-model", calls[0].Fallbacks);
        Assert.Equal(("small-model", "text"), (calls[1].ModelId, calls[1].Outcome));
        Assert.Equal(50, calls[1].PromptTokens);
    }
}
