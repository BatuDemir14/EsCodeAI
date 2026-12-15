using System.Threading.Channels;
using EsCode.Application.Interfaces;
using EsCode.Application.Models.Observability;
using EsCode.Application.Services.Agent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EsCode.Application.Services.Observability;

/// <summary>
/// Writes turn traces on a background task: the turn only snapshots its trace (microseconds) and goes on. Every
/// <see cref="PruneEveryWrites"/> writes (and after the first) the store is pruned to the retention period and
/// size cap from the settings. A failed write is logged and dropped; it never reaches the turn.
/// </summary>
public sealed class TurnTraceSink : ITurnTraceSink
{
    public const int PruneEveryWrites = 25;

    private readonly ITurnTraceRepository _repository;
    private readonly ISettingsService _settings;
    private readonly ILogger<TurnTraceSink> _logger;
    private readonly Channel<PendingTrace> _queue = Channel.CreateUnbounded<PendingTrace>(new UnboundedChannelOptions { SingleReader = true });
    private readonly object _gate = new();
    private Task? _worker;
    private Task _lastWritten = Task.CompletedTask;
    private int _writes;

    public TurnTraceSink(ITurnTraceRepository repository, ISettingsService settings, ILogger<TurnTraceSink>? logger = null)
    {
        _repository = repository;
        _settings = settings;
        _logger = logger ?? NullLogger<TurnTraceSink>.Instance;
    }

    public void Submit(AgentTurnState state)
    {
        try
        {
            if (state.Trace.Submitted || string.IsNullOrEmpty(state.UserMessage.Id)) return;
            state.Trace.Submitted = true;
            var record = state.Trace.ToRecord(state);
            var pending = new PendingTrace(record, state.Trace.RequestTexts(record.Id), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            lock (_gate)
            {
                _worker ??= Task.Run(ProcessAsync);
                _lastWritten = pending.Written.Task;
                _queue.Writer.TryWrite(pending);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NullReferenceException or ArgumentException)
        {
            _logger.LogWarning(ex, "Turn trace could not be prepared.");
        }
    }

    public Task FlushAsync(CancellationToken ct = default)
    {
        Task last;
        lock (_gate) last = _lastWritten;
        return last.WaitAsync(ct);
    }

    private async Task ProcessAsync()
    {
        await foreach (var pending in _queue.Reader.ReadAllAsync())
        {
            try
            {
                await _repository.SaveAsync(pending.Record, pending.RequestTexts);
                if (Interlocked.Increment(ref _writes) % PruneEveryWrites == 1)
                {
                    var settings = await _settings.GetSettingsAsync();
                    await _repository.PruneAsync(
                        TraceRetention.Days(settings), TraceRetention.MaxBytes(settings), DateTime.UtcNow);
                }
            }
            catch (Exception ex)
            {
                // A trace is diagnostics: losing one must never surface as an error.
                _logger.LogWarning(ex, "Turn trace {TraceId} could not be written.", pending.Record.Id);
            }
            finally
            {
                pending.Written.TrySetResult();
            }
        }
    }

    private sealed record PendingTrace(TurnTraceRecord Record, IReadOnlyList<TraceRequestText> RequestTexts, TaskCompletionSource Written);
}
