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
public sealed class SettingsController : ControllerBase
{
    private readonly ISettingsService _settingsService;
    private readonly IAuditRepository _auditRepository;

    public SettingsController(
        ISettingsService settingsService,
        IAuditRepository auditRepository)
    {
        _settingsService = settingsService;
        _auditRepository = auditRepository;
    }

    [HttpGet("settings")]
    public async Task<ActionResult<AppSettings>> GetSettings(CancellationToken ct)
    {
        var settings = await _settingsService.GetSettingsAsync(ct);
        if (string.IsNullOrWhiteSpace(settings.ActiveWorkspacePath))
        {
            var defaultWs = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            if (Directory.Exists(defaultWs))
            {
                settings.ActiveWorkspacePath = defaultWs;
            }
        }
        return Ok(settings);
    }

    [HttpPut("settings")]
    public async Task<ActionResult<AppSettings>> SaveSettings([FromBody] AppSettings settings, CancellationToken ct)
    {
        var saved = await _settingsService.SaveSettingsAsync(settings, ct);
        await _auditRepository.LogAsync(new AuditLogEntry
        {
            Category = "Settings",
            Action = "UpdateAppSettings",
            Allowed = true,
            Details = $"AllowWrite={saved.AllowAgentFileWrite}, AllowTerminal={saved.AllowAgentTerminal}, DefaultModel={saved.DefaultModelId}"
        }, ct);
        return Ok(saved);
    }

    [HttpGet("settings/audit")]
    public async Task<ActionResult<List<AuditLogEntry>>> GetAuditLogs([FromQuery] int limit = 100, CancellationToken ct = default)
        => Ok(await _auditRepository.GetRecentLogsAsync(limit, ct));
}
