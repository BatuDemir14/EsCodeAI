using System.Reflection;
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
public sealed class HealthController : ControllerBase
{
    /// <summary>
    /// Open without the session token so a launcher can poll for start-up; it reveals nothing about the user.
    /// A launcher that sends its token learns from <c>authorized</c> whether this backend belongs to it.
    /// </summary>
    /// <summary>The build version (packaged builds take it from desktop/package.json, see scripts/publish-backend.mjs).</summary>
    private static readonly string AppVersion =
        typeof(HealthController).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0] ?? "0.0.0";

    [HttpGet("health")]
    [AllowWithoutApiToken]
    public IActionResult Health() => Ok(new
    {
        status = "ok",
        service = "EsCode.Api (.NET 10 SOLID Host)",
        version = AppVersion,
        timestampUtc = DateTime.UtcNow,
        authorized = HttpContext.Items[ApiTokenMiddleware.AuthorizedItemKey] is true
    });
}
