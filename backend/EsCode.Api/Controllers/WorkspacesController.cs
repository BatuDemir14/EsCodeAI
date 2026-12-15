using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>Workspaces: named sets of project folders (roots) that are open together.</summary>
[ApiController]
[Route("api/workspaces")]
public sealed class WorkspacesController : ControllerBase
{
    private readonly IWorkspaceRepository _workspaces;
    private readonly ISettingsService _settingsService;

    public WorkspacesController(IWorkspaceRepository workspaces, ISettingsService settingsService)
    {
        _workspaces = workspaces;
        _settingsService = settingsService;
    }

    [HttpGet]
    public async Task<ActionResult<List<Workspace>>> GetAll(CancellationToken ct)
        => Ok(await _workspaces.GetAllAsync(ct));

    [HttpGet("{id}")]
    public async Task<ActionResult<Workspace>> Get(string id, CancellationToken ct)
    {
        var workspace = await _workspaces.GetAsync(id, ct);
        return workspace is null ? NotFound(UnknownWorkspace(id)) : Ok(workspace);
    }

    [HttpPost]
    [BadRequestOnError]
    public async Task<ActionResult<Workspace>> Create([FromBody] CreateWorkspaceDto dto, CancellationToken ct)
        => Ok(await _workspaces.CreateAsync(dto.Name, dto.Paths ?? [], ct));

    /// <summary>
    /// Opens one folder: returns its single-root workspace (created when missing) and makes it the active
    /// workspace, so it is the one restored on the next start.
    /// </summary>
    [HttpPost("open")]
    [BadRequestOnError]
    public async Task<ActionResult<Workspace>> OpenFolder([FromBody] OpenFolderDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.Path) || !Path.IsPathFullyQualified(dto.Path) || !Directory.Exists(dto.Path))
        {
            return BadRequest(new ApiError($"Workspace directory does not exist: '{dto.Path}'"));
        }

        var workspace = await _workspaces.GetOrCreateForPathAsync(dto.Path, ct);
        var settings = await _settingsService.GetSettingsAsync(ct);
        settings.ActiveWorkspaceId = workspace.Id;
        settings.ActiveWorkspacePath = workspace.Roots[0].Path;
        await _settingsService.SaveSettingsAsync(settings, ct);
        return Ok(workspace);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        if (!await _workspaces.DeleteAsync(id, ct))
        {
            return NotFound(UnknownWorkspace(id));
        }

        var settings = await _settingsService.GetSettingsAsync(ct);
        if (string.Equals(settings.ActiveWorkspaceId, id, StringComparison.Ordinal))
        {
            settings.ActiveWorkspaceId = null;
            await _settingsService.SaveSettingsAsync(settings, ct);
        }

        return NoContent();
    }

    [HttpPost("{id}/roots")]
    [BadRequestOnError]
    public async Task<ActionResult<Workspace>> AddRoot(string id, [FromBody] AddWorkspaceRootDto dto, CancellationToken ct)
    {
        if (await _workspaces.GetAsync(id, ct) is null)
        {
            return NotFound(UnknownWorkspace(id));
        }

        return Ok(await _workspaces.AddRootAsync(id, dto.Path, dto.Name, ct));
    }

    [HttpDelete("{id}/roots/{rootId}")]
    public async Task<ActionResult<Workspace>> RemoveRoot(string id, string rootId, CancellationToken ct)
    {
        var workspace = await _workspaces.GetAsync(id, ct);
        if (workspace is null)
        {
            return NotFound(UnknownWorkspace(id));
        }

        if (workspace.FindRootById(rootId) is null)
        {
            return NotFound(new ApiError($"Root '{rootId}' not found in workspace '{id}'."));
        }

        return Ok(await _workspaces.RemoveRootAsync(id, rootId, ct));
    }

    private static ApiError UnknownWorkspace(string id) => new($"Workspace '{id}' not found.");
}
