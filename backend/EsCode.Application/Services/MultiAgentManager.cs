using System.Collections.Concurrent;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services;

public sealed class MultiAgentManager : IMultiAgentManager
{
    private readonly ConcurrentDictionary<string, AgentJob> _jobs = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _tokens = new();
    private readonly object _sync = new();

    public IReadOnlyList<AgentJob> GetJobs()
    {
        return _jobs.Values
            .OrderByDescending(j => j.StartedAtUtc)
            .Take(50)
            .ToList();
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
        return job;
    }

    public void UpdateJob(string jobId, Action<AgentJob> mutator)
    {
        if (_jobs.TryGetValue(jobId, out var job))
        {
            lock (_sync)
            {
                mutator(job);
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
                job.Status = AgentTaskStatus.Cancelled;
                job.CompletedAtUtc = DateTime.UtcNow;
                job.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Job cancelled by user.");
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
