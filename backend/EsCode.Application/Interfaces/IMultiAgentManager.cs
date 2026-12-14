using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IMultiAgentManager
{
    /// <summary>The 50 most recent jobs, plus every worktree job not cleaned up yet.</summary>
    IReadOnlyList<AgentJob> GetJobs();

    AgentJob? GetJob(string jobId);

    /// <summary>Adds a job built by the caller (a background job) with a cancellation source of its own.</summary>
    AgentJob RegisterJob(AgentJob job);
    AgentJob CreateJob(string name, string role, string prompt, string modeId, string modelId, string? sessionId = null, string? parentJobId = null);
    void UpdateJob(string jobId, Action<AgentJob> mutator);
    bool CancelJob(string jobId);
    CancellationToken GetJobToken(string jobId, CancellationToken linkedToken);
}
