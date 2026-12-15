using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Services.Customization;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>User customisation records: rules, skills and MCP server definitions.</summary>
public sealed class CustomizationRepository : IRulesSkillsService
{
    private readonly SqliteConnectionFactory _db;

    public CustomizationRepository(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public Task<List<CustomRule>> GetRulesAsync(CancellationToken ct = default)
        => SqliteJson.ReadTableAsync<CustomRule>(_db, "rules");

    public Task<CustomRule> SaveRuleAsync(CustomRule rule, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rule.Id)) rule.Id = "rule-" + Guid.NewGuid().ToString("N")[..8];
        using var conn = _db.OpenConnection();
        SqliteJson.UpsertRow(conn, "rules", rule.Id, rule, hasTimestamp: false);
        return Task.FromResult(rule);
    }

    public Task DeleteRuleAsync(string id, CancellationToken ct = default)
        => SqliteJson.DeleteRowAsync(_db, "rules", id);

    public async Task<List<AgentSkill>> GetSkillsAsync(string? workspaceRoot = null, CancellationToken ct = default)
    {
        var dbSkills = await SqliteJson.ReadTableAsync<AgentSkill>(_db, "skills");
        foreach (var stored in dbSkills)
        {
            stored.Source = "user";
            stored.FilePath = null;
        }
        // A stored skill keeps its slash name: a workspace SKILL.md with the same folder name is left out.
        var taken = new HashSet<string>(
            dbSkills.Select(s => CustomizationPaths.NormalizeName(s.SlashCommand)), StringComparer.OrdinalIgnoreCase);
        dbSkills.AddRange(await WorkspaceSkillLoader.LoadAsync(workspaceRoot, taken, ct));
        return dbSkills;
    }

    public Task<AgentSkill> SaveSkillAsync(AgentSkill skill, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(skill.Id)) skill.Id = "skill-" + Guid.NewGuid().ToString("N")[..8];
        skill.SlashCommand = skill.SlashCommand.Trim().TrimStart('/');
        skill.Source = "user";
        skill.FilePath = null;
        using var conn = _db.OpenConnection();
        SqliteJson.UpsertRow(conn, "skills", skill.Id, skill, hasTimestamp: false);
        return Task.FromResult(skill);
    }

    public Task DeleteSkillAsync(string id, CancellationToken ct = default)
        => SqliteJson.DeleteRowAsync(_db, "skills", id);

    public Task<List<McpServerConfig>> GetMcpServersAsync(CancellationToken ct = default)
        => SqliteJson.ReadTableAsync<McpServerConfig>(_db, "mcp_servers");

    public Task<McpServerConfig> SaveMcpServerAsync(McpServerConfig server, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(server.Id)) server.Id = "mcp-" + Guid.NewGuid().ToString("N")[..8];
        using var conn = _db.OpenConnection();
        SqliteJson.UpsertRow(conn, "mcp_servers", server.Id, server, hasTimestamp: false);
        return Task.FromResult(server);
    }

    public Task DeleteMcpServerAsync(string id, CancellationToken ct = default)
        => SqliteJson.DeleteRowAsync(_db, "mcp_servers", id);
}
