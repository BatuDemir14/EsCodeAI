using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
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

    public CustomizationController(
        IRulesSkillsService rulesSkillsService)
    {
        _rulesSkillsService = rulesSkillsService;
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
