using System.Runtime.CompilerServices;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.CodeIndex.Ask;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Tests.Agent;
using EsCode.Tests.Completion;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// The live behaviour of "Modele sor": text streamed as it arrives, little thinking and JSON mode requested, the
/// output cap, an answer cut off at the limit and continued, a markdown answer kept whole, and cancellation.
/// </summary>
public sealed class CodeGraphAskStreamingTests : IDisposable
{
    private const string Controller = "api:src/controllers/paymentController.ts";
    private const string Service = "api:src/services/paymentService.ts";

    private readonly AgentTestHost _host = new();
    private readonly ChunkedLlm _llm = new();
    private readonly Workspace _workspace;
    private readonly CodeGraphAskService _service;

    public CodeGraphAskStreamingTests()
    {
        _workspace = GraphSampleWorkspace.WriteTo(_host.Workspace);
        var index = _host.Get<ICodeIndexService>();
        foreach (var root in _workspace.Roots) index.BuildAsync(root.Path, force: false).GetAwaiter().GetResult();
        _service = new CodeGraphAskService(
            index,
            _host.Get<ISettingsService>(),
            _host.Get<IProviderModelResolver>(),
            new FixedLlmClientFactory(_llm),
            new CodeGraphAskContextBuilder(_host.Get<IWorkspaceService>()))
        { Timeout = TimeSpan.FromSeconds(10) };
    }

    public void Dispose() => _host.Dispose();

    private static CodeGraphAskRequest Request(string? continueFrom = null) =>
        new("Bu servis nereye bağlı?", NodeId: Controller, Depth: 1, ProviderId: "local-lmstudio", ModelId: "mock-model", ContinueFrom: continueFrom);

    [Fact]
    public async Task Ask_StreamsContextThenTextPieces_AndAsksForJsonWithLittleThinking()
    {
        _llm.Script = [new("{\"summary\":"), new("\"Ödeme alır.\"}"), new(FinishReason: "stop")];
        var events = new List<CodeGraphAskEvent>();

        var response = await _service.AskAsync(_workspace.Roots, Request(), e =>
        {
            events.Add(e);
            return Task.CompletedTask;
        });

        Assert.Equal(CodeGraphAskEvent.Context, events[0].Type);
        Assert.Equal(Controller, events[0].Handles!["N1"]);
        Assert.Equal("mock-model", events[0].ModelId);
        Assert.Equal(["{\"summary\":", "\"Ödeme alır.\"}"], events.Skip(1).Select(e => e.Text));
        Assert.Equal("Ödeme alır.", response.Answer!.Summary);
        Assert.False(response.Answer.Truncated);

        var call = Assert.Single(_llm.Requests);
        Assert.True(call.JsonResponse);
        Assert.Equal(ThinkingLevel.Low, call.Thinking);
        Assert.InRange(call.MaxTokens, 512, CodeGraphAskLimits.MaxOutputTokens);
        Assert.True(call.MaxTokens > 1200);
    }

    [Fact]
    public async Task Ask_CutOffAtTheLimit_IsMarked_AndContinueReturnsTheWholeAnswer()
    {
        _llm.Script = [new("## Özet\nPaymentController, N2 servisini çağırır ve"), new(FinishReason: "length")];

        var first = await _service.AskAsync(_workspace.Roots, Request());

        Assert.True(first.Answer!.Truncated);
        Assert.False(first.Answer.Structured);

        _llm.Script = [new(" kaydeder."), new(FinishReason: "stop")];
        var second = await _service.AskAsync(_workspace.Roots, Request(continueFrom: first.Answer.RawText));

        Assert.False(second.Answer!.Truncated);
        Assert.Contains("çağırır ve kaydeder.", second.Answer.Summary);
        var call = _llm.Requests.Last();
        Assert.False(call.JsonResponse);
        Assert.Equal("assistant", call.Messages[^2].Role);
        Assert.Equal(CodeGraphAskPrompt.ContinueInstruction, call.Messages[^1].Content);
    }

    [Fact]
    public async Task Ask_MarkdownAnswer_IsKeptWhole_WithHandlesNamed_AndFilesHighlighted()
    {
        var markdown = """
            ## useAuth ne yapıyor?
            Ödeme akışının girişidir.

            ### Bağlantılar
            - `N2`: servis katmanı, `{ amount }` ile çağrılır
            - N1 kendisi

            ```ts
            this.service.charge({ amount });
            ```
            Son paragraf.
            """;
        _llm.Script = [new(markdown), new(FinishReason: "stop")];

        var response = await _service.AskAsync(_workspace.Roots, Request());

        var answer = response.Answer!;
        Assert.False(answer.Structured);
        Assert.StartsWith("## useAuth ne yapıyor?", answer.Summary);
        Assert.EndsWith("Son paragraf.", answer.Summary);
        Assert.Contains("- `src/services/paymentService.ts`: servis katmanı", answer.Summary);
        Assert.DoesNotContain("N2", answer.Summary);
        Assert.Contains(Service, answer.NodeIds);
        Assert.Contains(Controller, answer.NodeIds);
    }

    [Fact]
    public async Task Ask_Cancelled_CancelsTheModelCall()
    {
        _llm.Script = [new("ilk parça"), new(Block: true)];
        using var cts = new CancellationTokenSource();

        var ask = _service.AskAsync(_workspace.Roots, Request(), e =>
        {
            if (e.Type == CodeGraphAskEvent.Delta) cts.Cancel();
            return Task.CompletedTask;
        }, cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask);
        await _llm.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>One scripted step: a text piece, a finish reason, or "wait until cancelled".</summary>
    private sealed record Step(string? Text = null, string? FinishReason = null, bool Block = false);

    /// <summary>A model that streams its script piece by piece and records each request.</summary>
    private sealed class ChunkedLlm : ILlmClient
    {
        public List<Step> Script { get; set; } = [];
        public List<LlmCompletionRequest> Requests { get; } = [];
        public TaskCompletionSource CancellationObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

        public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(LlmCompletionRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            Requests.Add(request);
            foreach (var step in Script)
            {
                await Task.Yield();
                if (step.Block)
                {
                    try
                    {
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        CancellationObserved.TrySetResult();
                        throw;
                    }
                }
                yield return new LlmStreamChunk(ContentDelta: step.Text, FinishReason: step.FinishReason);
            }
        }

        public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new List<LlmModelInfo>());

        public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
            Task.FromResult((true, "ok", 1L));
    }
}
