using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>
/// Slash commands for the chat composer: the built-in prompt commands plus the custom ones from
/// <c>.escode/commands/*.md</c> of every workspace root and <c>commands/*.md</c> in the application data
/// directory. Files are read on every request, so edits show up without a restart.
/// </summary>
[ApiController]
[Route("api/commands")]
[WorkspaceTargetErrors]
public sealed class CommandsController : ControllerBase
{
    private readonly ISlashCommandService _commands;
    private readonly ISettingsService _settingsService;
    private readonly WorkspaceRootResolver _roots;

    public CommandsController(ISlashCommandService commands, ISettingsService settingsService, WorkspaceRootResolver roots)
    {
        _commands = commands;
        _settingsService = settingsService;
        _roots = roots;
    }

    [HttpGet]
    public async Task<ActionResult<SlashCommandListDto>> List(
        [FromQuery] string? workspaceId,
        [FromQuery] string? workspacePath,
        CancellationToken ct)
    {
        List<string> roots;
        if (!string.IsNullOrWhiteSpace(workspaceId))
        {
            roots = (await _roots.LoadAsync(workspaceId, ct)).Roots.Select(r => r.Path).ToList();
        }
        else
        {
            var path = !string.IsNullOrWhiteSpace(workspacePath)
                ? workspacePath
                : (await _settingsService.GetSettingsAsync(ct)).ActiveWorkspacePath;
            roots = string.IsNullOrWhiteSpace(path) ? [] : [path];
        }

        var catalog = _commands.Load(roots);
        return Ok(new SlashCommandListDto(
            catalog.Commands
                .Select(c => new SlashCommandDto(
                    c.InvocationName, c.Description, c.Source, c.ModeId, c.ModelId, c.AcceptsArguments,
                    c.Shadowed ? SlashCommand.UserSource : null))
                .ToList(),
            catalog.Problems));
    }
}
