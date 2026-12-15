using System.Collections.Concurrent;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services;

public sealed class MultiAgentManager : IMultiAgentManager
{
    private readonly ConcurrentDictionary<string, AgentJob> _jobs = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _tokens = new();
    private readonly IAgentJobRepository? _repository;
    private readonly object _sync = new();

    public MultiAgentManager(IAgentJobRepository? repository = null)
    {
        _repository = repository;
        if (_repository is not null)
        {
            foreach (var job in _repository.LoadRecentJobs(50))
            {
                _jobs[job.Id] = job;
            }
        }
    }

    public IReadOnlyList<AgentJob> GetJobs()
    {
        var recent = _jobs.Values.OrderByDescending(j => j.StartedAtUtc).Take(50);
        var openWorktreeJobs = _jobs.Values.Where(j => j.Isolation == JobIsolationMode.Worktree && !j.CleanedUp);
        return recent.Union(openWorktreeJobs)
            .OrderByDescending(j => j.StartedAtUtc)
            .ToList();
    }

    public AgentJob? GetJob(string jobId) => _jobs.TryGetValue(jobId, out var job) ? job : null;

    public AgentJob RegisterJob(AgentJob job)
    {
        _jobs[job.Id] = job;
        _tokens[job.Id] = new CancellationTokenSource();
        lock (_sync)
        {
            _repository?.UpsertJob(job);
        }
        return job;
    }

    public AgentJob CreateJob(
        string name,
        string role,
        string prompt,
        string modeId,
        string modelId,
        string? sessionId = null,
        string? parentJobId = null)
    {
        var job = new AgentJob
        {
            Name = name,
            Role = role,
            TaskPrompt = prompt,
            ModeId = modeId,
            ModelId = modelId,
            SessionId = sessionId,
            ParentJobId = parentJobId,
            Status = AgentTaskStatus.Running,
            StartedAtUtc = DateTime.UtcNow
        };

        _jobs[job.Id] = job;
        _tokens[job.Id] = new CancellationTokenSource();
        _repository?.UpsertJob(job);
        return job;
    }

    public void UpdateJob(string jobId, Action<AgentJob> mutator)
    {
        if (_jobs.TryGetValue(jobId, out var job))
        {
            lock (_sync)
            {
                mutator(job);
                _repository?.UpsertJob(job);
            }
        }
    }

    public bool CancelJob(string jobId)
    {
        if (_tokens.TryGetValue(jobId, out var cts))
        {
            cts.Cancel();
        }

        if (_jobs.TryGetValue(jobId, out var job))
        {
            lock (_sync)
            {
                if (job.Status is AgentTaskStatus.Completed or AgentTaskStatus.Failed or AgentTaskStatus.Cancelled or AgentTaskStatus.Interrupted)
                {
                    return false;
                }
                job.Status = AgentTaskStatus.Cancelled;
                job.CompletedAtUtc = DateTime.UtcNow;
                job.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Job cancelled by user.");
                _repository?.UpsertJob(job);
            }
            return true;
        }

        return false;
    }

    public CancellationToken GetJobToken(string jobId, CancellationToken linkedToken)
    {
        if (!_tokens.TryGetValue(jobId, out var jobCts))
        {
            return linkedToken;
        }

        var linked = CancellationTokenSource.CreateLinkedTokenSource(jobCts.Token, linkedToken);
        return linked.Token;
    }
}
