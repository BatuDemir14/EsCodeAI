using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>
/// A model whose calls wait until <see cref="Release"/> (or until the call is cancelled), so a test can hold jobs in the
/// middle of their turn. <see cref="Entered"/> counts calls that started waiting.
/// </summary>
public sealed class GateLlm : ILlmClient
{
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _sync = new();
    private readonly List<TaskCompletionSource> _enteredWaiters = [];
    private int _entered;

    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    public int Entered
    {
        get
        {
            lock (_sync) return _entered;
        }
    }

    /// <summary>Completes once at least <paramref name="count"/> calls are waiting.</summary>
    public Task WhenEnteredAsync(int count)
    {
        lock (_sync)
        {
            if (_entered >= count) return Task.CompletedTask;
            var tcs = new TaskCompletionSource(count, TaskCreationOptions.RunContinuationsAsynchronously);
            _enteredWaiters.Add(tcs);
            return tcs.Task;
        }
    }

    public void Release() => _release.TrySetResult();

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        lock (_sync)
        {
            _entered++;
            foreach (var waiter in _enteredWaiters.Where(w => (int)w.Task.AsyncState! <= _entered).ToList())
            {
                _enteredWaiters.Remove(waiter);
                waiter.TrySetResult();
            }
        }
        await _release.Task.WaitAsync(ct);
        yield return new LlmStreamChunk(ContentDelta: "Tamamlandı.", PromptTokens: 10, CompletionTokens: 5);
    }

    public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
        Task.FromResult(new List<LlmModelInfo>());

    public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
        Task.FromResult((true, "Mock OK", 1L));
}
