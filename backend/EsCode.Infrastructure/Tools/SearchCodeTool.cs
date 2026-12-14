using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Tools;

public sealed class SearchCodeTool : IToolHandler
{
    private const int MaxHits = 40;

    private readonly IWorkspaceService _workspaceService;
    public SearchCodeTool(IWorkspaceService workspaceService) => _workspaceService = workspaceService;

    public string Name => "search_code";
    public string Description => "Search for a text or symbol query across all text files in the workspace (ranked by symbol declarations and relevance). Searches every workspace root unless 'path' narrows it.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.SearchCode;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            query = new { type = "string", description = "Text or identifier to search for" },
            path = new { type = "string", description = "Optional folder to search in: 'sub/dir', or 'rootName:' / 'rootName:sub/dir' when the workspace has several roots" }
        },
        required = new[] { "query" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var query = ListDirectoryTool.ExtractStringAny(argumentsJson, "query", "pattern", "search", "q") ?? string.Empty;
        var scope = ListDirectoryTool.ExtractStringAny(argumentsJson, "path", "root", "dir", "directory", "folder");

        var lines = new List<string>();
        if (IsWholeWorkspace(scope))
        {
            var roots = context.Workspace.Roots;
            if (roots.Count == 0)
            {
                // Same failure as before: no folder is open.
                _workspaceService.ResolveLocation(context.Workspace, ".");
            }

            var perRoot = Math.Max(10, MaxHits / Math.Max(1, roots.Count));
            foreach (var root in roots)
            {
                var hits = await _workspaceService.SearchInWorkspaceAsync(root.Path, query, perRoot, ct);
                lines.AddRange(hits.Select(h => Format(root, roots.Count > 1, h)));
            }
        }
        else
        {
            var location = _workspaceService.ResolveLocation(context.Workspace, scope);
            var hits = await _workspaceService.SearchInWorkspaceAsync(location.Root.Path, query, MaxHits * 4, ct);
            lines.AddRange(hits
                .Where(h => IsUnder(h.RelativePath, location.RelativePath))
                .Take(MaxHits)
                .Select(h => Format(location.Root, location.IsMultiRoot, h)));
        }

        return lines.Count == 0
            ? new ToolExecutionResult(true, true, $"No matches found for '{query}'.")
            : new ToolExecutionResult(true, true, string.Join("\n", lines));
    }

    private static bool IsWholeWorkspace(string? scope) =>
        string.IsNullOrWhiteSpace(scope) || scope.Trim() is "." or "/" or "\\";

    private static bool IsUnder(string relativePath, string folder) =>
        folder.Length == 0 ||
        relativePath.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
        relativePath.StartsWith(folder.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);

    private static string Format(WorkspaceRoot root, bool multiRoot, CodeSearchHit hit) =>
        multiRoot
            ? $"{root.Name}:{hit.RelativePath}:{hit.LineNumber}: {hit.LinePreview}"
            : $"{hit.RelativePath}:{hit.LineNumber}: {hit.LinePreview}";
}
