using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class CustomizationController : ControllerBase
{
    private readonly IRulesSkillsService _rulesSkillsService;
    private readonly IProjectRulesLoader _projectRulesLoader;
    private readonly ISettingsService _settingsService;
    private readonly WorkspaceRootResolver _roots;

    public CustomizationController(
        IRulesSkillsService rulesSkillsService,
        IProjectRulesLoader projectRulesLoader,
        ISettingsService settingsService,
        WorkspaceRootResolver roots)
    {
        _roots = roots;
        _rulesSkillsService = rulesSkillsService;
        _projectRulesLoader = projectRulesLoader;
        _settingsService = settingsService;
    }

    /// <summary>
    /// The project rule files (AGENTS.md, CLAUDE.md, .cursorrules, .escode/rules/*.md) that are loaded into the
    /// system prompt for this workspace. Only names and sizes are returned, never file contents.
    /// </summary>
    [HttpGet("customize/project-rules")]
    [WorkspaceTargetErrors]
    public async Task<ActionResult<ProjectRulesDto>> GetProjectRules(
        [FromQuery] string? workspacePath,
        [FromQuery] string? workspaceId,
        CancellationToken ct)
    {
        List<string> roots;
        if (!string.IsNullOrWhiteSpace(workspaceId))
        {
            // Every root of the workspace, the same set the agent's system prompt is built from.
            roots = (await _roots.LoadAsync(workspaceId, ct)).Roots.Select(r => r.Path).ToList();
        }
        else
        {
            var workspace = !string.IsNullOrWhiteSpace(workspacePath)
                ? workspacePath
                : (await _settingsService.GetSettingsAsync(ct)).ActiveWorkspacePath;
            roots = string.IsNullOrWhiteSpace(workspace) ? [] : [workspace];
        }

        var rules = roots.Count == 0 ? ProjectRules.Empty : _projectRulesLoader.Load(roots);
        return Ok(new ProjectRulesDto(rules.Files, rules.Truncated, ProjectRulesLoader.MaxTotalTokens));
    }

    [HttpGet("customize/rules")]
    public async Task<ActionResult<List<CustomRule>>> GetRules(CancellationToken ct)
        => Ok(await _rulesSkillsService.GetRulesAsync(ct));

    [HttpPost("customize/rules")]
    public async Task<ActionResult<CustomRule>> SaveRule([FromBody] CustomRule rule, CancellationToken ct)
        => Ok(await _rulesSkillsService.SaveRuleAsync(rule, ct));

    [HttpDelete("customize/rules/{id}")]
    public async Task<IActionResult> DeleteRule(string id, CancellationToken ct)
    {
        await _rulesSkillsService.DeleteRuleAsync(id, ct);
        return NoContent();
    }

    [HttpGet("customize/skills")]
    public async Task<ActionResult<List<AgentSkill>>> GetSkills([FromQuery] string? workspacePath, CancellationToken ct)
        => Ok(await _rulesSkillsService.GetSkillsAsync(workspacePath, ct));

    [HttpPost("customize/skills")]
    public async Task<ActionResult<AgentSkill>> SaveSkill([FromBody] AgentSkill skill, CancellationToken ct)
        => Ok(await _rulesSkillsService.SaveSkillAsync(skill, ct));

    [HttpDelete("customize/skills/{id}")]
    public async Task<IActionResult> DeleteSkill(string id, CancellationToken ct)
    {
        await _rulesSkillsService.DeleteSkillAsync(id, ct);
        return NoContent();
    }

    [HttpGet("customize/mcp")]
    public async Task<ActionResult<List<McpServerConfig>>> GetMcpServers(CancellationToken ct)
        => Ok(await _rulesSkillsService.GetMcpServersAsync(ct));

    [HttpPost("customize/mcp")]
    public async Task<ActionResult<McpServerConfig>> SaveMcpServer([FromBody] McpServerConfig server, CancellationToken ct)
        => Ok(await _rulesSkillsService.SaveMcpServerAsync(server, ct));

    [HttpDelete("customize/mcp/{id}")]
    public async Task<IActionResult> DeleteMcpServer(string id, CancellationToken ct)
    {
        await _rulesSkillsService.DeleteMcpServerAsync(id, ct);
        return NoContent();
    }
}
