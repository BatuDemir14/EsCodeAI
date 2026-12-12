using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class SystemAndSettingsController : ControllerBase
{
    private readonly ISettingsService _settingsService;
    private readonly IAuditRepository _auditRepository;
    private readonly ISecretProtector _secretProtector;
    private readonly ILlmClientFactory _llmClientFactory;
    private readonly IModePolicyService _modePolicyService;

    public SystemAndSettingsController(
        ISettingsService settingsService,
        IAuditRepository auditRepository,
        ISecretProtector secretProtector,
        ILlmClientFactory llmClientFactory,
        IModePolicyService modePolicyService)
    {
        _settingsService = settingsService;
        _auditRepository = auditRepository;
        _secretProtector = secretProtector;
        _llmClientFactory = llmClientFactory;
        _modePolicyService = modePolicyService;
    }

    [HttpGet("health")]
    public IActionResult Health() => Ok(new
    {
        status = "ok",
        service = "EsCode.Api (.NET 10 SOLID Host)",
        timestampUtc = DateTime.UtcNow
    });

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

    // Model Studio Endpoints
    public sealed record SaveProviderDto(
        LlmProviderConfig Provider,
        string? RawApiKey);

    public sealed record ProviderViewDto(
        string Id,
        string Name,
        int Kind,
        string BaseUrl,
        bool HasApiKey,
        string MaskedApiKey,
        bool IsLocal,
        bool IsEnabled,
        string DefaultModel,
        List<LlmModelInfo> Models);

    [HttpGet("models/providers")]
    public async Task<ActionResult<List<ProviderViewDto>>> GetProviders(CancellationToken ct)
    {
        var list = await _settingsService.GetProvidersAsync(ct);
        var dtos = new List<ProviderViewDto>(list.Count);
        foreach (var p in list)
        {
            var plain = string.IsNullOrWhiteSpace(p.EncryptedApiKey) ? string.Empty : _secretProtector.Unprotect(p.EncryptedApiKey);
            dtos.Add(ToProviderDto(p, plain));
        }
        return Ok(dtos);
    }

    [HttpPost("models/providers")]
    public async Task<ActionResult<ProviderViewDto>> SaveProvider([FromBody] SaveProviderDto dto, CancellationToken ct)
    {
        var saved = await _settingsService.SaveProviderAsync(dto.Provider, dto.RawApiKey, ct);
        var plain = await _settingsService.GetDecryptedApiKeyAsync(saved.Id, ct);
        return Ok(ToProviderDto(saved, plain));
    }

    [HttpDelete("models/providers/{id}")]
    public async Task<IActionResult> DeleteProvider(string id, CancellationToken ct)
    {
        await _settingsService.DeleteProviderAsync(id, ct);
        return NoContent();
    }

    [HttpPost("models/providers/{id}/discover")]
    public async Task<ActionResult<ProviderViewDto>> DiscoverModels(string id, CancellationToken ct)
    {
        var provider = await _settingsService.GetProviderAsync(id, ct);
        if (provider is null) return NotFound(new { error = "Provider not found." });

        var apiKey = await _settingsService.GetDecryptedApiKeyAsync(id, ct);
        var client = _llmClientFactory.CreateClient(provider.Kind);
        try
        {
            var models = await client.DiscoverModelsAsync(provider, apiKey, ct);
            if (models.Count > 0)
            {
                provider.Models = models;
                if (string.IsNullOrWhiteSpace(provider.DefaultModel) ||
                    models.All(m => !string.Equals(m.Id, provider.DefaultModel, StringComparison.OrdinalIgnoreCase)))
                {
                    provider.DefaultModel = models[0].Id;
                }
                await _settingsService.SaveProviderAsync(provider, null, ct);
            }
            return Ok(ToProviderDto(provider, apiKey));
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = $"Model discovery failed: {ex.Message}" });
        }
    }

    [HttpPost("models/providers/{id}/test")]
    public async Task<IActionResult> TestProvider(string id, [FromQuery] string? modelId, CancellationToken ct)
    {
        var provider = await _settingsService.GetProviderAsync(id, ct);
        if (provider is null) return NotFound(new { error = "Provider not found." });

        var apiKey = await _settingsService.GetDecryptedApiKeyAsync(id, ct);
        var client = _llmClientFactory.CreateClient(provider.Kind);
        var (success, message, latencyMs) = await client.TestConnectionAsync(provider, apiKey, modelId, ct);
        return Ok(new { success, message, latencyMs });
    }

    // Modes Endpoints
    [HttpGet("modes")]
    public async Task<ActionResult<List<ModeProfile>>> GetModes(CancellationToken ct)
        => Ok(await _modePolicyService.GetAllModesAsync(ct));

    [HttpPost("modes")]
    public async Task<ActionResult<ModeProfile>> SaveCustomMode([FromBody] ModeProfile profile, CancellationToken ct)
        => Ok(await _modePolicyService.SaveCustomModeAsync(profile, ct));

    [HttpDelete("modes/{id}")]
    public async Task<IActionResult> DeleteCustomMode(string id, CancellationToken ct)
    {
        await _modePolicyService.DeleteCustomModeAsync(id, ct);
        return NoContent();
    }

    private ProviderViewDto ToProviderDto(LlmProviderConfig p, string plainKey) =>
        new(
            p.Id,
            p.Name,
            (int)p.Kind,
            p.BaseUrl,
            !string.IsNullOrWhiteSpace(plainKey),
            _secretProtector.Mask(plainKey),
            p.IsLocal,
            p.IsEnabled,
            p.DefaultModel,
            p.Models);
}
