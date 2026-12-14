using System.Collections.Concurrent;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace EsCode.Tests.Completion;

/// <summary>
/// Scripted completion model: each call takes the next step (text, failure, or "block until cancelled").
/// With an empty script the call answers "x". Records requests and whether a blocked call saw cancellation.
/// </summary>
public sealed class FakeCompletionLlm : ILlmClient
{
    private readonly ConcurrentQueue<Func<CancellationToken, IAsyncEnumerable<LlmStreamChunk>>> _script = new();

    public ConcurrentQueue<LlmCompletionRequest> Requests { get; } = new();
    public TaskCompletionSource CallStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource CancellationObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    public FakeCompletionLlm EnqueueText(string text, int promptTokens = 120, int completionTokens = 12)
    {
        _script.Enqueue(_ => Yield(new LlmStreamChunk(ContentDelta: text, PromptTokens: promptTokens, CompletionTokens: completionTokens)));
        return this;
    }

    public FakeCompletionLlm EnqueueFailure(Exception ex)
    {
        _script.Enqueue(_ => Throw(ex));
        return this;
    }

    public FakeCompletionLlm EnqueueBlockUntilCancelled()
    {
        _script.Enqueue(BlockAsync);
        return this;
    }

    public IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(LlmCompletionRequest request, CancellationToken ct = default)
    {
        Requests.Enqueue(request);
        CallStarted.TrySetResult();
        return _script.TryDequeue(out var step) ? step(ct) : Yield(new LlmStreamChunk(ContentDelta: "x"));
    }

    private async IAsyncEnumerable<LlmStreamChunk> BlockAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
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
        yield break;
    }

    private static async IAsyncEnumerable<LlmStreamChunk> Yield(LlmStreamChunk chunk)
    {
        await Task.Yield();
        yield return chunk;
    }

    private static async IAsyncEnumerable<LlmStreamChunk> Throw(Exception ex)
    {
        await Task.Yield();
        if (ex is not null) throw ex;
        yield break;
    }

    public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
        Task.FromResult(new List<LlmModelInfo>());

    public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
        Task.FromResult((true, "ok", 1L));
}

/// <summary>Always hands out the given client.</summary>
public sealed class FixedLlmClientFactory(ILlmClient client) : ILlmClientFactory
{
    public ILlmClient CreateClient(LlmProviderKind kind) => client;
}

/// <summary>Keeps every formatted log line with its level.</summary>
public sealed class ListLogger<T> : ILogger<T>
{
    public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Enqueue((logLevel, formatter(state, exception)));
}

/// <summary>A clock that only moves when told to.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
