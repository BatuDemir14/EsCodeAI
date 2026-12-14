using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// A model that never runs out of script: every call is answered by a function of the call index and the
/// request, so a test can describe a model that misbehaves for as long as the agent keeps asking.
/// </summary>
public sealed class FuncLlm : ILlmClient
{
    private readonly Func<int, LlmCompletionRequest, IReadOnlyList<LlmStreamChunk>> _respond;
    private int _calls;
    private int _toolCallIds;

    public FuncLlm(Func<int, LlmCompletionRequest, IReadOnlyList<LlmStreamChunk>> respond) => _respond = respond;

    public List<LlmCompletionRequest> Requests { get; } = new();
    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    /// <summary>Invoked after the given chunk index of a call was yielded; lets a test cancel mid-stream.</summary>
    public Action<int, int>? AfterChunk { get; set; }

    public static IReadOnlyList<LlmStreamChunk> Text(string text) =>
        [new LlmStreamChunk(ContentDelta: text, PromptTokens: 50, CompletionTokens: 15)];

    public IReadOnlyList<LlmStreamChunk> Calls(params (string Name, string ArgsJson)[] calls) =>
        calls.Select(c => new LlmStreamChunk(
            CompletedToolCall: new LlmToolCall($"fc{Interlocked.Increment(ref _toolCallIds)}", c.Name, c.ArgsJson),
            PromptTokens: 50,
            CompletionTokens: 25)).ToList();

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        int index;
        lock (Requests)
        {
            index = _calls++;
            Requests.Add(request);
        }

        await Task.Yield();
        var chunks = _respond(index, request);
        for (int i = 0; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            yield return chunks[i];
            AfterChunk?.Invoke(index, i);
        }
        ct.ThrowIfCancellationRequested();
    }

    public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
        Task.FromResult(new List<LlmModelInfo>());

    public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
        Task.FromResult((true, "Mock OK", 1L));
}
