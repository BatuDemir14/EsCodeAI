using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

public sealed class GitDiffTool : IToolHandler
{
    private const string NoDiff = "(no unstaged diff)";

    private readonly IGitService _gitService;
    private readonly IWorkspaceService _workspaceService;

    public GitDiffTool(IGitService gitService, IWorkspaceService workspaceService)
    {
        _gitService = gitService;
        _workspaceService = workspaceService;
    }

    public string Name => "git_diff";
    public string Description =>
        "View git diff of uncommitted changes for a specific file, for one workspace root (`root`), " +
        "or for every root when neither is given.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.GitRead;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "Optional relative file path (rootName:relative/path when the workspace has several roots)" },
            root = new { type = "string", description = GitToolRoots.RootParameterDescription }
        }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var path = ListDirectoryTool.ExtractStringAny(argumentsJson, "path", "file_path", "filePath");
        var rootName = GitToolRoots.RequestedRootName(argumentsJson);
        var roots = context.Workspace.Roots;

        if (rootName is not null)
        {
            if (!GitToolRoots.TryFind(context, rootName, out var root, out var error))
            {
                return new ToolExecutionResult(true, false, error);
            }

            // The path must stay inside the named root; an address naming another root is rejected.
            var relative = string.IsNullOrWhiteSpace(path) ? null : ResolveInRoot(context, root, path);
            return Diff(await _gitService.GetDiffAsync(root.Path, relative, staged: false, ct));
        }

        if (roots.Count <= 1)
        {
            return Diff(await _gitService.GetDiffAsync(context.WorkspacePath, path, staged: false, ct));
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            var location = _workspaceService.ResolveLocation(context.Workspace, path);
            return Diff(await _gitService.GetDiffAsync(location.Root.Path, location.RelativePath, staged: false, ct));
        }

        var sb = new StringBuilder();
        foreach (var root in roots)
        {
            var status = await _gitService.GetStatusAsync(root.Path, ct);
            sb.AppendLine($"### Root: {root.Name}");
            if (!status.IsGitRepo)
            {
                sb.AppendLine("(not a Git repository)");
            }
            else
            {
                var diff = await _gitService.GetDiffAsync(root.Path, null, staged: false, ct);
                sb.AppendLine(string.IsNullOrWhiteSpace(diff) ? NoDiff : diff.TrimEnd());
            }
            sb.AppendLine();
        }
        return new ToolExecutionResult(true, true, sb.ToString());
    }

    /// <summary>A plain relative path is relative to <paramref name="root"/>; an address or absolute path must point into it.</summary>
    private string ResolveInRoot(ToolExecutionContext context, WorkspaceRoot root, string path)
    {
        var location = WorkspaceAddress.TrySplit(path, out _, out _) || Path.IsPathRooted(path)
            ? _workspaceService.ResolveLocation(context.Workspace, path)
            : WorkspaceAddress.ResolveInRoot(context.Workspace, root, path);
        if (!string.Equals(location.Root.Id, root.Id, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Path '{path}' is not inside workspace root '{root.Name}'.");
        }
        return location.RelativePath;
    }

    private static ToolExecutionResult Diff(string diff) =>
        new(true, true, string.IsNullOrWhiteSpace(diff) ? NoDiff : diff);
}
