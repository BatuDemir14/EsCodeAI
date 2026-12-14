using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>
/// Runtime side of the MCP client: server status and tools, restart/stop, stderr log, per-tool approval settings and
/// the approval of servers that a workspace's <c>.mcp.json</c> defines. Server definitions are edited under
/// <c>/api/customize/mcp</c>.
/// </summary>
[ApiController]
[Route("api/mcp")]
[WorkspaceTargetErrors]
public sealed class McpController : ControllerBase
{
    private readonly IMcpClientManager _mcp;
    private readonly WorkspaceRootResolver _roots;

    public McpController(IMcpClientManager mcp, WorkspaceRootResolver roots)
    {
        _mcp = mcp;
        _roots = roots;
    }

    [HttpGet("status")]
    public async Task<ActionResult<IReadOnlyList<McpServerStatus>>> GetStatus([FromQuery] string? workspaceId, CancellationToken ct)
        => Ok(await _mcp.GetStatusAsync(await LoadWorkspaceAsync(workspaceId, ct), ct));

    [HttpPost("servers/{key}/restart")]
    public async Task<IActionResult> Restart(string key, [FromQuery] string? workspaceId, CancellationToken ct)
        => await _mcp.RestartAsync(key, await LoadWorkspaceAsync(workspaceId, ct), ct)
            ? NoContent()
            : NotFound(new ApiError($"MCP sunucusu '{key}' başlatılamaz (bilinmiyor, kapalı ya da onay bekliyor)."));

    [HttpPost("servers/{key}/stop")]
    public async Task<IActionResult> Stop(string key)
    {
        await _mcp.StopAsync(key);
        return NoContent();
    }

    [HttpGet("servers/{key}/log")]
    public ActionResult<IReadOnlyList<string>> GetLog(string key) => Ok(_mcp.GetLog(key));

    [HttpPut("servers/{key}/tools/{toolName}/policy")]
    public async Task<IActionResult> SetToolPolicy(string key, string toolName, [FromBody] McpToolPolicy policy, CancellationToken ct)
        => await _mcp.SetToolPolicyAsync(key, toolName, policy, ct)
            ? NoContent()
            : NotFound(new ApiError($"MCP sunucusu '{key}' bulunamadı."));

    /// <summary>Approves a workspace server's exact command (as shown to the user) and starts it.</summary>
    [HttpPost("servers/{key}/approve")]
    public async Task<IActionResult> Approve(string key, [FromQuery] string? workspaceId, [FromBody] McpApproveDto dto, CancellationToken ct)
    {
        var workspace = await _roots.LoadAsync(workspaceId, ct);
        return await _mcp.ApproveWorkspaceServerAsync(workspace, key, dto.Fingerprint ?? string.Empty, ct)
            ? NoContent()
            : Conflict(new ApiError("Sunucu tanımı onay penceresinde gösterilenden farklı; listeyi yenileyip tekrar onaylayın."));
    }

    private async Task<Workspace?> LoadWorkspaceAsync(string? workspaceId, CancellationToken ct)
        => string.IsNullOrWhiteSpace(workspaceId) ? null : await _roots.LoadAsync(workspaceId, ct);
}
