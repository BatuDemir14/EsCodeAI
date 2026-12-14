using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services;
using EsCode.Domain.Entities;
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
    private readonly IWorkspaceRepository _workspaces;

    public WorkspaceController(
        IWorkspaceService workspaceService,
        IGitService gitService,
        IDiffReviewService diffReviewService,
        ISettingsService settingsService,
        IWorkspaceRepository workspaces)
    {
        _workspaces = workspaces;
        _workspaceService = workspaceService;
        _gitService = gitService;
        _diffReviewService = diffReviewService;
        _settingsService = settingsService;
    }

    /// <summary>
    /// <c>workspacePath</c>: tree of that folder. <c>workspaceId</c>: a container node whose children are the
    /// root trees (each carries rootId/rootPath; paths below are relative to their root). <c>workspaceId</c> +
    /// <c>rootId</c>: the tree of that root only.
    /// </summary>
    [HttpGet("tree")]
    public async Task<ActionResult<WorkspaceNode>> GetTree(
        [FromQuery] string? workspacePath,
        [FromQuery] string? workspaceId,
        [FromQuery] string? rootId,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(workspaceId))
        {
            return await GetWorkspaceTreeAsync(workspaceId, rootId, ct);
        }

        if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
        {
            return BadRequest(new { error = $"Workspace directory does not exist: '{workspacePath}'" });
        }

        var tree = await BuildAnnotatedTreeAsync(workspacePath, ct);
        await RememberActiveFolderAsync(workspacePath, ct);
        return Ok(tree);
    }

    private async Task<ActionResult<WorkspaceNode>> GetWorkspaceTreeAsync(string workspaceId, string? rootId, CancellationToken ct)
    {
        var workspace = await _workspaces.GetAsync(workspaceId, ct);
        if (workspace is null)
        {
            return NotFound(new ApiError($"Workspace '{workspaceId}' not found."));
        }

        var roots = workspace.Roots;
        if (!string.IsNullOrWhiteSpace(rootId))
        {
            var root = workspace.FindRootById(rootId);
            if (root is null)
            {
                return NotFound(new ApiError($"Root '{rootId}' not found in workspace '{workspaceId}'."));
            }
            roots = [root];
        }

        var rootNodes = new List<WorkspaceNode>();
        foreach (var root in roots)
        {
            // A root whose folder is gone stays visible as an empty node instead of failing the whole tree.
            var node = Directory.Exists(root.Path)
                ? await BuildAnnotatedTreeAsync(root.Path, ct)
                : new WorkspaceNode { IsDirectory = true };
            node.Name = root.Name;
            node.RootId = root.Id;
            node.RootPath = root.Path;
            rootNodes.Add(node);
        }

        var settings = await _settingsService.GetSettingsAsync(ct);
        if (!string.Equals(settings.ActiveWorkspaceId, workspace.Id, StringComparison.Ordinal))
        {
            settings.ActiveWorkspaceId = workspace.Id;
            settings.ActiveWorkspacePath = workspace.Roots.FirstOrDefault()?.Path ?? settings.ActiveWorkspacePath;
            await _settingsService.SaveSettingsAsync(settings, ct);
        }

        if (!string.IsNullOrWhiteSpace(rootId))
        {
            return Ok(rootNodes[0]);
        }

        return Ok(new WorkspaceNode
        {
            Name = workspace.Name,
            IsDirectory = true,
            HasPendingDiff = rootNodes.Any(n => n.HasPendingDiff),
            Children = rootNodes
        });
    }

    private async Task<WorkspaceNode> BuildAnnotatedTreeAsync(string folder, CancellationToken ct)
    {
        var tree = await _workspaceService.GetWorkspaceTreeAsync(folder, ct);
        var gitStatus = await _gitService.GetStatusAsync(folder, ct);
        var pendingDiffs = await _diffReviewService.GetDiffsAsync(folder, DiffReviewStatus.Pending, ct);

        var gitMap = gitStatus.Changes
            .GroupBy(c => c.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().DisplayStatus, StringComparer.OrdinalIgnoreCase);
        var diffSet = new HashSet<string>(pendingDiffs.Select(d => d.RelativePath), StringComparer.OrdinalIgnoreCase);

        AnnotateNode(tree, gitMap, diffSet);
        return tree;
    }

    /// <summary>
    /// Persists the folder a path-based client opened. It also becomes the active workspace, unless the
    /// active workspace already contains that folder as one of its roots.
    /// </summary>
    private async Task RememberActiveFolderAsync(string workspacePath, CancellationToken ct)
    {
        var settings = await _settingsService.GetSettingsAsync(ct);
        var active = string.IsNullOrWhiteSpace(settings.ActiveWorkspaceId)
            ? null
            : await _workspaces.GetAsync(settings.ActiveWorkspaceId, ct);
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspacePath));
        bool folderIsActiveRoot = active?.Roots.Any(r =>
            string.Equals(Path.TrimEndingDirectorySeparator(r.Path), folder, StringComparison.OrdinalIgnoreCase)) == true;

        bool changed = false;
        if (!folderIsActiveRoot)
        {
            settings.ActiveWorkspaceId = (await _workspaces.GetOrCreateForPathAsync(workspacePath, ct)).Id;
            changed = true;
        }

        if (!string.Equals(settings.ActiveWorkspacePath, workspacePath, StringComparison.OrdinalIgnoreCase) &&
            (!folderIsActiveRoot || active!.Roots.Count == 1))
        {
            settings.ActiveWorkspacePath = workspacePath;
            changed = true;
        }

        if (changed)
        {
            await _settingsService.SaveSettingsAsync(settings, ct);
        }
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
    [BadRequestOnError]
    public async Task<IActionResult> ReadFile(
        [FromQuery] string? workspacePath,
        [FromQuery] string path,
        [FromQuery] string? workspaceId,
        [FromQuery] string? rootId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workspaceId))
        {
            var content = await _workspaceService.ReadFileAsync(workspacePath ?? string.Empty, path, ct);
            return Ok(new { path, content });
        }

        var location = await ResolveLocationAsync(workspaceId, rootId, path, ct);
        return Ok(new
        {
            path = location.RelativePath,
            content = await _workspaceService.ReadFileAsync(location.Root.Path, location.RelativePath, ct),
            rootId = location.Root.Id,
            rootName = location.Root.Name
        });
    }

    [HttpPut("file")]
    [BadRequestOnError]
    public async Task<IActionResult> WriteFile([FromBody] WriteFileDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.WorkspaceId))
        {
            await _workspaceService.WriteFileDirectAsync(dto.WorkspacePath ?? string.Empty, dto.Path, dto.Content, ct);
            return Ok(new { saved = true, path = dto.Path });
        }

        var location = await ResolveLocationAsync(dto.WorkspaceId, dto.RootId, dto.Path, ct);
        if (location.RelativePath.Length == 0)
        {
            throw new ArgumentException("A file path inside the root is required.");
        }

        await _workspaceService.WriteFileDirectAsync(location.Root.Path, location.RelativePath, dto.Content, ct);
        return Ok(new { saved = true, path = location.RelativePath, rootId = location.Root.Id, rootName = location.Root.Name });
    }

    [HttpPost("folder")]
    [BadRequestOnError]
    public async Task<IActionResult> CreateFolder([FromBody] CreateFolderDto dto, CancellationToken ct)
    {
        await _workspaceService.CreateDirectoryAsync(dto.WorkspacePath, dto.Path, ct);
        return Ok(new { created = true });
    }

    [HttpPost("rename")]
    [BadRequestOnError]
    public async Task<IActionResult> Rename([FromBody] RenameDto dto, CancellationToken ct)
    {
        await _workspaceService.RenamePathAsync(dto.WorkspacePath, dto.OldPath, dto.NewPath, ct);
        return Ok(new { renamed = true });
    }

    [HttpDelete("path")]
    [BadRequestOnError]
    public async Task<IActionResult> DeletePath([FromQuery] string workspacePath, [FromQuery] string path, CancellationToken ct)
    {
        await _workspaceService.DeletePathAsync(workspacePath, path, ct);
        return Ok(new { deleted = true });
    }

    [HttpGet("search")]
    [BadRequestOnError]
    public async Task<ActionResult<List<CodeSearchHit>>> Search(
        [FromQuery] string? workspacePath,
        [FromQuery] string query,
        [FromQuery] string? workspaceId,
        [FromQuery] string? rootId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workspaceId))
        {
            return Ok(await _workspaceService.SearchInWorkspaceAsync(workspacePath ?? string.Empty, query, 80, ct));
        }

        var workspace = await LoadWorkspaceAsync(workspaceId, ct);
        var roots = string.IsNullOrWhiteSpace(rootId) ? workspace.Roots : [FindRoot(workspace, rootId)];
        var perRoot = Math.Max(20, 80 / Math.Max(1, roots.Count));

        var hits = new List<CodeSearchHit>();
        foreach (var root in roots)
        {
            foreach (var hit in await _workspaceService.SearchInWorkspaceAsync(root.Path, query, perRoot, ct))
            {
                hit.RootId = root.Id;
                hit.RootName = root.Name;
                hits.Add(hit);
            }
        }
        return Ok(hits);
    }

    /// <summary>With a root id the path is relative to that root; without one it is a <c>rootName:path</c> address.</summary>
    private async Task<WorkspaceFileLocation> ResolveLocationAsync(string workspaceId, string? rootId, string path, CancellationToken ct)
    {
        var workspace = await LoadWorkspaceAsync(workspaceId, ct);
        return string.IsNullOrWhiteSpace(rootId)
            ? _workspaceService.ResolveLocation(workspace, path)
            : WorkspaceAddress.ResolveInRoot(workspace, FindRoot(workspace, rootId), path);
    }

    private async Task<Workspace> LoadWorkspaceAsync(string workspaceId, CancellationToken ct) =>
        await _workspaces.GetAsync(workspaceId, ct)
        ?? throw new KeyNotFoundException($"Workspace '{workspaceId}' not found.");

    private static WorkspaceRoot FindRoot(Workspace workspace, string rootId) =>
        workspace.FindRootById(rootId)
        ?? throw new KeyNotFoundException($"Root '{rootId}' not found in workspace '{workspace.Id}'.");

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
