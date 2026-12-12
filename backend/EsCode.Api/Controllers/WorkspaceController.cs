using EsCode.Application.Interfaces;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

[ApiController]
[Route("api/workspace")]
public sealed class WorkspaceController : ControllerBase
{
    private readonly IWorkspaceService _workspaceService;
    private readonly IGitService _gitService;
    private readonly IDiffReviewService _diffReviewService;
    private readonly ISettingsService _settingsService;

    public WorkspaceController(
        IWorkspaceService workspaceService,
        IGitService gitService,
        IDiffReviewService diffReviewService,
        ISettingsService settingsService)
    {
        _workspaceService = workspaceService;
        _gitService = gitService;
        _diffReviewService = diffReviewService;
        _settingsService = settingsService;
    }

    [HttpGet("tree")]
    public async Task<ActionResult<WorkspaceNode>> GetTree([FromQuery] string workspacePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
        {
            return BadRequest(new { error = $"Workspace directory does not exist: '{workspacePath}'" });
        }

        var tree = await _workspaceService.GetWorkspaceTreeAsync(workspacePath, ct);
        var gitStatus = await _gitService.GetStatusAsync(workspacePath, ct);
        var pendingDiffs = await _diffReviewService.GetDiffsAsync(workspacePath, DiffReviewStatus.Pending, ct);

        var gitMap = gitStatus.Changes
            .GroupBy(c => c.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().DisplayStatus, StringComparer.OrdinalIgnoreCase);
        var diffSet = new HashSet<string>(pendingDiffs.Select(d => d.RelativePath), StringComparer.OrdinalIgnoreCase);

        AnnotateNode(tree, gitMap, diffSet);

        // Persist active workspace in settings
        var settings = await _settingsService.GetSettingsAsync(ct);
        if (!string.Equals(settings.ActiveWorkspacePath, workspacePath, StringComparison.OrdinalIgnoreCase))
        {
            settings.ActiveWorkspacePath = workspacePath;
            await _settingsService.SaveSettingsAsync(settings, ct);
        }

        return Ok(tree);
    }

    private static void AnnotateNode(
        WorkspaceNode node,
        Dictionary<string, string> gitMap,
        HashSet<string> diffSet)
    {
        if (!node.IsDirectory)
        {
            if (gitMap.TryGetValue(node.RelativePath, out var gs))
            {
                node.GitStatus = gs;
            }
            if (diffSet.Contains(node.RelativePath))
            {
                node.HasPendingDiff = true;
            }
            return;
        }

        foreach (var child in node.Children)
        {
            AnnotateNode(child, gitMap, diffSet);
            if (child.HasPendingDiff) node.HasPendingDiff = true;
        }
    }

    [HttpGet("file")]
    public async Task<IActionResult> ReadFile([FromQuery] string workspacePath, [FromQuery] string path, CancellationToken ct)
    {
        try
        {
            var content = await _workspaceService.ReadFileAsync(workspacePath, path, ct);
            return Ok(new { path, content });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    public sealed record WriteFileDto(string WorkspacePath, string Path, string Content);

    [HttpPut("file")]
    public async Task<IActionResult> WriteFile([FromBody] WriteFileDto dto, CancellationToken ct)
    {
        try
        {
            await _workspaceService.WriteFileDirectAsync(dto.WorkspacePath, dto.Path, dto.Content, ct);
            return Ok(new { saved = true, path = dto.Path });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    public sealed record CreateFolderDto(string WorkspacePath, string Path);

    [HttpPost("folder")]
    public async Task<IActionResult> CreateFolder([FromBody] CreateFolderDto dto, CancellationToken ct)
    {
        try
        {
            await _workspaceService.CreateDirectoryAsync(dto.WorkspacePath, dto.Path, ct);
            return Ok(new { created = true });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    public sealed record RenameDto(string WorkspacePath, string OldPath, string NewPath);

    [HttpPost("rename")]
    public async Task<IActionResult> Rename([FromBody] RenameDto dto, CancellationToken ct)
    {
        try
        {
            await _workspaceService.RenamePathAsync(dto.WorkspacePath, dto.OldPath, dto.NewPath, ct);
            return Ok(new { renamed = true });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpDelete("path")]
    public async Task<IActionResult> DeletePath([FromQuery] string workspacePath, [FromQuery] string path, CancellationToken ct)
    {
        try
        {
            await _workspaceService.DeletePathAsync(workspacePath, path, ct);
            return Ok(new { deleted = true });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("search")]
    public async Task<ActionResult<List<CodeSearchHit>>> Search([FromQuery] string workspacePath, [FromQuery] string query, CancellationToken ct)
        => Ok(await _workspaceService.SearchInWorkspaceAsync(workspacePath, query, 80, ct));

    [HttpGet("browse")]
    public IActionResult BrowseDirectories([FromQuery] string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            var drives = DriveInfo.GetDrives()
                .Where(d => d.IsReady)
                .Select(d => new { name = d.Name, fullPath = d.RootDirectory.FullName })
                .ToList();
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            return Ok(new { currentPath = desktop, parentPath = Path.GetDirectoryName(desktop), directories = SafeListDirs(desktop), drives });
        }

        if (!Directory.Exists(path))
        {
            return BadRequest(new { error = $"Directory not found: {path}" });
        }

        var full = Path.GetFullPath(path);
        return Ok(new
        {
            currentPath = full,
            parentPath = Directory.GetParent(full)?.FullName,
            directories = SafeListDirs(full),
            drives = DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => new { name = d.Name, fullPath = d.RootDirectory.FullName })
        });
    }

    private static List<object> SafeListDirs(string dir)
    {
        var list = new List<object>();
        try
        {
            foreach (var d in Directory.EnumerateDirectories(dir).OrderBy(x => x))
            {
                var info = new DirectoryInfo(d);
                if ((info.Attributes & FileAttributes.Hidden) != 0) continue;
                list.Add(new { name = info.Name, fullPath = info.FullName });
            }
        }
        catch
        {
            // Ignore protected directories
        }
        return list;
    }
}
