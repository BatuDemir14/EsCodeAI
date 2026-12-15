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
public sealed class TerminalController : ControllerBase
{
    private readonly ITerminalService _terminalService;
    private readonly ISettingsService _settingsService;
    private readonly ITerminalApprovalService _terminalApprovalService;
    private readonly ITerminalStreamService _terminalStreamService;

    public TerminalController(
        ITerminalService terminalService,
        ISettingsService settingsService,
        ITerminalApprovalService terminalApprovalService,
        ITerminalStreamService terminalStreamService)
    {
        _terminalStreamService = terminalStreamService;
        _terminalService = terminalService;
        _settingsService = settingsService;
        _terminalApprovalService = terminalApprovalService;
    }

    [HttpPost("terminal/approvals/{approvalId}")]
    public IActionResult ResolveTerminalApproval(string approvalId, [FromBody] TerminalApprovalDecisionDto dto)
    {
        var decision = (dto.Decision ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "approve" or "approve_once" => TerminalApprovalDecision.ApproveOnce,
            "allow_always" or "approve_always" => TerminalApprovalDecision.ApproveAndAllowAlways,
            "allow_session" => TerminalApprovalDecision.ApproveForSession,
            _ => TerminalApprovalDecision.Reject
        };

        var resolved = _terminalApprovalService.ResolveApproval(approvalId, decision);
        return Ok(new { resolved, decision = decision.ToString() });
    }

    [HttpPost("terminal/run")]
    [BadRequestOnError]
    public async Task<ActionResult<TerminalCommandResult>> RunTerminal([FromBody] TerminalRunDto dto, CancellationToken ct)
    {
        var settings = await _settingsService.GetSettingsAsync(ct);
        if (_terminalService.IsDeniedCommand(dto.Command, settings))
        {
            return BadRequest(new { error = "Command blocked by Security Denylist." });
        }

        var res = await _terminalService.RunCommandAsync(dto.WorkspacePath, dto.Command, dto.TimeoutSeconds, ct);
        return Ok(res);
    }

    [HttpPost("terminal/stream")]
    public async Task StreamTerminal([FromBody] TerminalRunDto dto, CancellationToken ct)
    {
        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";

        var settings = await _settingsService.GetSettingsAsync(ct);
        if (_terminalService.IsDeniedCommand(dto.Command, settings))
        {
            var deniedJson = System.Text.Json.JsonSerializer.Serialize(new { type = "stderr", text = "Command blocked by Security Denylist." });
            await Response.WriteAsync($"data: {deniedJson}\n\n", ct);
            await Response.Body.FlushAsync(ct);
            return;
        }

        using var writeLock = new SemaphoreSlim(1, 1);
        async Task SendChunkAsync(string type, string text, int? exitCode = null)
        {
            await writeLock.WaitAsync(CancellationToken.None);
            try
            {
                var payload = System.Text.Json.JsonSerializer.Serialize(new { type, text, exitCode });
                await Response.WriteAsync($"data: {payload}\n\n", CancellationToken.None);
                await Response.Body.FlushAsync(CancellationToken.None);
            }
            catch { }
            finally { writeLock.Release(); }
        }

        var exitCode = await _terminalStreamService.RunAsync(dto.WorkspacePath, dto.Command, (type, text) => SendChunkAsync(type, text), ct);
        if (exitCode is null)
        {
            await SendChunkAsync("exit", "\n[Stopped by user (Ctrl+C)]\n", -1);
        }
        else
        {
            await SendChunkAsync("exit", string.Empty, exitCode);
        }
    }
}
