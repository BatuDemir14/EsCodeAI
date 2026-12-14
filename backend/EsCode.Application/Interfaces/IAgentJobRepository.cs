using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IAgentJobRepository
{
    List<AgentJob> LoadRecentJobs(int limit = 50);
    void UpsertJob(AgentJob job);
}
