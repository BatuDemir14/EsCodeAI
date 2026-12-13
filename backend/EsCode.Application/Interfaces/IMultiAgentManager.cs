using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IMultiAgentManager
{
    IReadOnlyList<AgentJob> GetJobs();
    AgentJob CreateJob(string name, string role, string prompt, string modeId, string modelId, string? sessionId = null, string? parentJobId = null);
    void UpdateJob(string jobId, Action<AgentJob> mutator);
    bool CancelJob(string jobId);
    CancellationToken GetJobToken(string jobId, CancellationToken linkedToken);
}
