using EsCode.Application.Models;

namespace EsCode.Infrastructure.CodeIndex;

/// <summary>In-memory state of one root's index: the write gate, the running build and what the status endpoint reports.</summary>
internal sealed class CodeIndexRootState
{
    private readonly Lock _sync = new();
    private CancellationTokenSource? _running;

    public CodeIndexRootState(CodeIndexDatabase database)
    {
        Database = database;
    }

    public CodeIndexDatabase Database { get; }

    /// <summary>Held by whoever writes to the index; one writer at a time.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    public string? Activity { get; private set; }

    public int ProgressProcessed { get; private set; }

    public int ProgressTotal { get; private set; }

    public string? Error { get; private set; }

    public CodeIndexRunResult? LastRun { get; private set; }

    public int QueuedBuilds;

    /// <summary>Incremented when the index is deleted; see <see cref="CodeIndexJob"/>.</summary>
    public int Generation;

    public void Begin(CancellationTokenSource running)
    {
        lock (_sync)
        {
            _running = running;
            Activity = CodeIndexStatus.StateIndexing;
            ProgressProcessed = 0;
            ProgressTotal = 0;
            Error = null;
        }
    }

    public void Report(int processed, int total)
    {
        ProgressProcessed = processed;
        ProgressTotal = total;
    }

    public void End(CodeIndexRunResult? result, string? error)
    {
        lock (_sync)
        {
            _running = null;
            Activity = null;
            Error = error;
            if (result is not null) LastRun = result;
        }
    }

    /// <summary>Asks the running build, if any, to stop.</summary>
    public void CancelRunning()
    {
        lock (_sync)
        {
            try
            {
                _running?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The build finished between the check and the call.
            }
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            Error = null;
            LastRun = null;
            ProgressProcessed = 0;
            ProgressTotal = 0;
        }
    }
}
