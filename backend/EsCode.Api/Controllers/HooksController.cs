using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>
/// User-defined hooks (issue #16): the user's <c>hooks.json</c> in the application data directory and
/// <c>.escode/hooks.json</c> of every workspace root, with approval of project hooks and per-hook on/off.
/// Files are read on every request.
/// </summary>
[ApiController]
[Route("api/hooks")]
[WorkspaceTargetErrors]
public sealed class HooksController : ControllerBase
{
    private readonly IHookCatalogService _catalog;
    private readonly IHookDispatcher _dispatcher;
    private readonly ISettingsService _settingsService;
    private readonly WorkspaceRootResolver _roots;
    private readonly IHookConfigEditor _editor;

    public HooksController(
        IHookCatalogService catalog,
        IHookDispatcher dispatcher,
        ISettingsService settingsService,
        WorkspaceRootResolver roots,
        IHookConfigEditor editor)
    {
        _editor = editor;
        _catalog = catalog;
        _dispatcher = dispatcher;
        _settingsService = settingsService;
        _roots = roots;
    }

    [HttpGet]
    public async Task<ActionResult<HookListDto>> List(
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

        var catalog = _catalog.Load(roots);
        var lastRuns = _dispatcher.LastRuns;
        var files = catalog.Files
            .Select(f => new HookFileDto(
                f.Source,
                f.RootPath,
                f.FilePath,
                f.Fingerprint,
                f.Approved,
                f.Hooks.Select(h => new HookDto(
                    h.Key, h.Event, h.Matcher, h.Command, h.Args, h.Shell, h.Cwd, h.Env, h.TimeoutSeconds,
                    catalog.IsEnabled(h),
                    lastRuns.TryGetValue(h.Key, out var run) ? run : null)).ToList()))
            .ToList();
        return Ok(new HookListDto(files, catalog.Files.SelectMany(f => f.Problems).ToList()));
    }

    [HttpPost("approve")]
    public IActionResult Approve([FromBody] HookApprovalDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.WorkspaceRoot) || string.IsNullOrWhiteSpace(dto.Fingerprint))
        {
            return BadRequest(new ApiError("Çalışma alanı kökü ve parmak izi gerekli."));
        }
        return _catalog.Approve(dto.WorkspaceRoot, dto.Fingerprint)
            ? NoContent()
            : Conflict(new ApiError("Hook dosyası gösterildikten sonra değişti; listeyi yenileyip yeniden inceleyin."));
    }

    [HttpPost("revoke")]
    public IActionResult Revoke([FromBody] HookApprovalDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.WorkspaceRoot)) return BadRequest(new ApiError("Çalışma alanı kökü gerekli."));
        _catalog.Revoke(dto.WorkspaceRoot);
        return NoContent();
    }

    [HttpPost("enabled")]
    public IActionResult SetEnabled([FromBody] HookEnabledDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Key)) return BadRequest(new ApiError("Hook anahtarı gerekli."));
        _catalog.SetEnabled(dto.Key, dto.Enabled);
        return NoContent();
    }

    /// <summary>
    /// Adds or replaces one hook (the user's own action in the settings UI). A project file changed this way loses its
    /// approval like after any other edit: its hooks stay off until the user reviews and approves the new content.
    /// </summary>
    [HttpPost("entries")]
    public ActionResult<HookEntrySavedDto> SaveEntry([FromBody] HookEntrySaveDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Command)) return BadRequest(new ApiError("Komut gerekli."));
        var result = _editor.Save(
            dto.Source,
            dto.WorkspaceRoot,
            dto.ReplaceKey,
            new HookEntryInput(dto.Event, dto.Matcher, dto.Command, dto.Args, dto.Shell, dto.Cwd, dto.TimeoutSeconds, dto.Env));
        if (!result.Ok) return BadRequest(new ApiError(result.Error!));
        return Ok(new HookEntrySavedDto(result.Hook!.Key, dto.Source == HookSources.Workspace));
    }

    /// <summary>Removes one hook from its file.</summary>
    [HttpPost("entries/delete")]
    public IActionResult DeleteEntry([FromBody] HookEntryDeleteDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Key)) return BadRequest(new ApiError("Hook anahtarı gerekli."));
        var result = _editor.Delete(dto.Source, dto.WorkspaceRoot, dto.Key);
        return result.Ok ? NoContent() : BadRequest(new ApiError(result.Error!));
    }
}
