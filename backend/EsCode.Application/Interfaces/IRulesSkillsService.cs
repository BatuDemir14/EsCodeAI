using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IRulesSkillsService
{
    Task<List<CustomRule>> GetRulesAsync(CancellationToken ct = default);
    Task<CustomRule> SaveRuleAsync(CustomRule rule, CancellationToken ct = default);
    Task DeleteRuleAsync(string id, CancellationToken ct = default);

    Task<List<AgentSkill>> GetSkillsAsync(string? workspaceRoot = null, CancellationToken ct = default);
    Task<AgentSkill> SaveSkillAsync(AgentSkill skill, CancellationToken ct = default);
    Task DeleteSkillAsync(string id, CancellationToken ct = default);

    Task<List<McpServerConfig>> GetMcpServersAsync(CancellationToken ct = default);
    Task<McpServerConfig> SaveMcpServerAsync(McpServerConfig server, CancellationToken ct = default);
    Task DeleteMcpServerAsync(string id, CancellationToken ct = default);
}
