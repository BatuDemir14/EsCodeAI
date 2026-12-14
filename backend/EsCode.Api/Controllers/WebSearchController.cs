using EsCode.Api.Contracts;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>Settings of the agent's <c>web_search</c> tool. API keys go in; they never come back out.</summary>
[ApiController]
[Route("api/web-search")]
public sealed class WebSearchController : ControllerBase
{
    private readonly IWebSearchSettingsStore _store;
    private readonly IAuditRepository _auditRepository;

    public WebSearchController(IWebSearchSettingsStore store, IAuditRepository auditRepository)
    {
        _store = store;
        _auditRepository = auditRepository;
    }

    [HttpGet("settings")]
    public ActionResult<WebSearchSettingsDto> GetSettings() => Ok(ToDto(_store.Get()));

    [HttpPut("settings")]
    public async Task<ActionResult<WebSearchSettingsDto>> SaveSettings([FromBody] SaveWebSearchSettingsDto dto, CancellationToken ct)
    {
        var provider = (dto.Provider ?? string.Empty).Trim().ToLowerInvariant();
        if (!WebSearchProviderIds.IsKnown(provider))
        {
            return BadRequest(new { error = $"Unknown web search provider '{dto.Provider}'." });
        }
        if (dto.ApiKey is { Length: > 512 })
        {
            return BadRequest(new { error = "The API key is too long." });
        }

        var view = _store.Save(provider, dto.ApiKey);
        await _auditRepository.LogAsync(new AuditLogEntry
        {
            Category = "Settings",
            Action = "UpdateWebSearchSettings",
            Allowed = true,
            Details = $"Provider={view.Provider}, KeyChanged={dto.ApiKey is not null}, Enabled={view.IsConfigured}"
        }, ct);
        return Ok(ToDto(view));
    }

    private static WebSearchSettingsDto ToDto(WebSearchSettingsView view) =>
        new(view.Provider, view.IsConfigured, view.ProvidersWithKey, WebSearchProviderIds.All);
}
