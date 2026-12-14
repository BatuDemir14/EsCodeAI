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
public sealed class ModesController : ControllerBase
{
    private readonly IModePolicyService _modePolicyService;

    public ModesController(
        IModePolicyService modePolicyService)
    {
        _modePolicyService = modePolicyService;
    }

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
}
