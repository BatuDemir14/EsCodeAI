using EsCode.Benchmarks.Definitions;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// Counts what a task run consumes and enforces the task's caps. The first cap that is reached is remembered
/// and the run is cancelled; the caller records it as a "cap hit" outcome.
/// </summary>
public sealed class RunLimitsMonitor : IDisposable
{
    public const string WallTimeCap = "wall_time";
    public const string ModelRoundTripsCap = "model_round_trips";
    public const string ToolCallsCap = "tool_calls";
    public const string TokensCap = "tokens";
    public const string TurnsCap = "turns";

    private readonly CancellationTokenSource _cts;
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _toolCalls = new(StringComparer.Ordinal);
    private string? _capHit;
    private int _modelRoundTrips;
    private int _toolCallCount;
    private long _promptTokens;
    private long _completionTokens;
    private long _cacheReadTokens;
    private long _cacheCreationTokens;

    public RunLimitsMonitor(BenchmarkLimits limits, CancellationToken outer = default)
    {
        Limits = limits;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
    }

    public BenchmarkLimits Limits { get; }

    /// <summary>Cancelled when a cap is reached (or the whole run is cancelled).</summary>
    public CancellationToken Token => _cts.Token;

    /// <summary>The first cap that was reached, or null.</summary>
    public string? CapHit
    {
        get { lock (_gate) { return _capHit; } }
    }

    public int ModelRoundTrips => Volatile.Read(ref _modelRoundTrips);
    public int ToolCalls => Volatile.Read(ref _toolCallCount);
    public long PromptTokens => Interlocked.Read(ref _promptTokens);
    public long CompletionTokens => Interlocked.Read(ref _completionTokens);
    public long CacheReadTokens => Interlocked.Read(ref _cacheReadTokens);
    public long CacheCreationTokens => Interlocked.Read(ref _cacheCreationTokens);

    public IReadOnlyDictionary<string, int> ToolCallsByTool
    {
        get { lock (_gate) { return new SortedDictionary<string, int>(_toolCalls, StringComparer.Ordinal); } }
    }

    /// <summary>Starts the wall-clock cap.</summary>
    public void StartClock()
    {
        var token = _cts.Token;
        _ = Task.Delay(TimeSpan.FromSeconds(Limits.WallTimeSeconds), token).ContinueWith(
            t =>
            {
                if (!t.IsCanceled)
                {
                    Trip(WallTimeCap);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>Called before each model request. False when the request must not be sent.</summary>
    public bool TryBeginModelCall()
    {
        if (CapHit is not null || _cts.IsCancellationRequested)
        {
            return false;
        }

        if (Volatile.Read(ref _modelRoundTrips) >= Limits.MaxModelRoundTrips)
        {
            Trip(ModelRoundTripsCap);
            return false;
        }

        Interlocked.Increment(ref _modelRoundTrips);
        return true;
    }

    public void RecordModelUsage(int promptTokens, int completionTokens, int cacheReadTokens, int cacheCreationTokens)
    {
        Interlocked.Add(ref _promptTokens, Math.Max(0, promptTokens));
        Interlocked.Add(ref _completionTokens, Math.Max(0, completionTokens));
        Interlocked.Add(ref _cacheReadTokens, Math.Max(0, cacheReadTokens));
        Interlocked.Add(ref _cacheCreationTokens, Math.Max(0, cacheCreationTokens));
        if (PromptTokens + CompletionTokens > Limits.MaxTokens)
        {
            Trip(TokensCap);
        }
    }

    public void RecordToolCall(string toolName)
    {
        lock (_gate)
        {
            _toolCalls[toolName] = _toolCalls.GetValueOrDefault(toolName) + 1;
        }
        if (Interlocked.Increment(ref _toolCallCount) > Limits.MaxToolCalls)
        {
            Trip(ToolCallsCap);
        }
    }

    /// <summary>Records the cap (the first one wins) and cancels the run.</summary>
    public void Trip(string cap)
    {
        lock (_gate)
        {
            _capHit ??= cap;
        }
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The run already ended.
        }
    }

    public void Dispose()
    {
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        _cts.Dispose();
    }
}
