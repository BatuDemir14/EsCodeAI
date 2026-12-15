using EsCode.Application.Interfaces;

namespace EsCode.Application.Services.BackgroundJobs;

/// <summary>
/// Runs background jobs at most <c>MaxParallelSubAgents</c> at a time (1-8); the rest wait in order. The limit is
/// read again whenever a slot frees up, so a changed setting applies to the next job.
/// </summary>
public sealed class BackgroundJobScheduler
{
    private readonly ISettingsService _settings;
    private readonly BackgroundJobRunner _runner;
    private readonly object _sync = new();
    private readonly LinkedList<BackgroundJobLaunch> _queue = new();
    private readonly Dictionary<string, Task> _running = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TaskCompletionSource> _finished = new(StringComparer.Ordinal);

    public BackgroundJobScheduler(ISettingsService settings, BackgroundJobRunner runner)
    {
        _settings = settings;
        _runner = runner;
    }

    public int RunningCount
    {
        get
        {
            lock (_sync) return _running.Count;
        }
    }

    public Task EnqueueAsync(BackgroundJobLaunch launch)
    {
        lock (_sync)
        {
            _finished[launch.Job.Id] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _queue.AddLast(launch);
        }
        return PumpAsync();
    }

    /// <summary>Takes a job out of the queue before it started; false when it is not waiting.</summary>
    public bool RemoveQueued(string jobId)
    {
        lock (_sync)
        {
            var node = _queue.First;
            while (node is not null && node.Value.Job.Id != jobId) node = node.Next;
            if (node is null) return false;
            _queue.Remove(node);
            Complete(jobId);
            return true;
        }
    }

    public bool IsActive(string jobId)
    {
        lock (_sync) return _running.ContainsKey(jobId) || _queue.Any(l => l.Job.Id == jobId);
    }

    /// <summary>Completes when the job is neither queued nor running (at once for an unknown job).</summary>
    public Task WhenFinished(string jobId)
    {
        lock (_sync) return _finished.TryGetValue(jobId, out var tcs) ? tcs.Task : Task.CompletedTask;
    }

    private async Task PumpAsync()
    {
        var settings = await _settings.GetSettingsAsync();
        var limit = Math.Clamp(settings.MaxParallelSubAgents, 1, 8);
        lock (_sync)
        {
            while (_running.Count < limit && _queue.First is { } node)
            {
                _queue.RemoveFirst();
                var launch = node.Value;
                _running[launch.Job.Id] = Task.Run(() => RunAndReleaseAsync(launch));
            }
        }
    }

    private async Task RunAndReleaseAsync(BackgroundJobLaunch launch)
    {
        try
        {
            await _runner.RunAsync(launch);
        }
        finally
        {
            lock (_sync)
            {
                _running.Remove(launch.Job.Id);
                Complete(launch.Job.Id);
            }
            await PumpAsync();
        }
    }

    private void Complete(string jobId)
    {
        if (_finished.Remove(jobId, out var tcs)) tcs.TrySetResult();
    }
}
