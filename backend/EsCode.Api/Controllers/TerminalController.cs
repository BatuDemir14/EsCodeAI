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

    public TerminalController(
        ITerminalService terminalService,
        ISettingsService settingsService,
        ITerminalApprovalService terminalApprovalService)
    {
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

        var isWindows = System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows);
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = isWindows ? "powershell.exe" : "/bin/sh",
            WorkingDirectory = string.IsNullOrWhiteSpace(dto.WorkspacePath) ? Environment.CurrentDirectory : dto.WorkspacePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        if (isWindows)
        {
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(dto.Command);
        }
        else
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(dto.Command);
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

        using var proc = new System.Diagnostics.Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) _ = SendChunkAsync("stdout", e.Data + "\n"); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) _ = SendChunkAsync("stderr", e.Data + "\n"); };

        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        try
        {
            await proc.WaitForExitAsync(ct);
            await SendChunkAsync("exit", string.Empty, proc.ExitCode);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            await SendChunkAsync("exit", "\n[Stopped by user (Ctrl+C)]\n", -1);
        }
    }
}
