using System.Runtime.CompilerServices;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// Wraps the model client of a benchmark run: counts model round-trips and tokens and stops the run when a
/// cap is reached. It changes nothing about the requests or the responses.
/// </summary>
public sealed class MeteredLlmClient : ILlmClient
{
    private const int CharsPerToken = 4;

    private readonly ILlmClient _inner;
    private readonly RunLimitsMonitor _monitor;

    public MeteredLlmClient(ILlmClient inner, RunLimitsMonitor monitor)
    {
        _inner = inner;
        _monitor = monitor;
    }

    public LlmProviderKind SupportedKind => _inner.SupportedKind;

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!_monitor.TryBeginModelCall())
        {
            throw new OperationCanceledException("Benchmark cap reached.");
        }

        int? prompt = null;
        int? completion = null;
        int cacheRead = 0;
        int cacheCreation = 0;
        long outputChars = 0;
        try
        {
            await foreach (var chunk in _inner.StreamChatAsync(request, ct).WithCancellation(ct))
            {
                if (chunk.PromptTokens is > 0) prompt = chunk.PromptTokens;
                if (chunk.CompletionTokens is > 0) completion = chunk.CompletionTokens;
                if (chunk.CacheReadTokens is > 0) cacheRead = chunk.CacheReadTokens.Value;
                if (chunk.CacheCreationTokens is > 0) cacheCreation = chunk.CacheCreationTokens.Value;
                outputChars += (chunk.ContentDelta?.Length ?? 0) + (chunk.ReasoningDelta?.Length ?? 0) +
                               (chunk.CompletedToolCall?.ArgumentsJson.Length ?? 0);
                yield return chunk;
            }
        }
        finally
        {
            // A provider that reports no usage is estimated, so the token cap still works.
            _monitor.RecordModelUsage(
                prompt ?? EstimateTokens(request.Messages.Sum(m => (long)(m.Content?.Length ?? 0))),
                completion ?? EstimateTokens(outputChars),
                cacheRead,
                cacheCreation);
        }
    }

    public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
        _inner.DiscoverModelsAsync(provider, apiKey, ct);

    public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(
        LlmProviderConfig provider,
        string apiKey,
        string? modelId,
        CancellationToken ct = default) =>
        _inner.TestConnectionAsync(provider, apiKey, modelId, ct);

    private static int EstimateTokens(long chars) => (int)Math.Min(int.MaxValue, (chars + CharsPerToken - 1) / CharsPerToken);
}
