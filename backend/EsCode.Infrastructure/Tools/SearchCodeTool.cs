using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

public sealed class SearchCodeTool : IToolHandler
{
    private readonly IWorkspaceService _workspaceService;
    public SearchCodeTool(IWorkspaceService workspaceService) => _workspaceService = workspaceService;

    public string Name => "search_code";
    public string Description => "Search for a text or symbol query across all text files in the workspace (ranked by symbol declarations and relevance).";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.SearchCode;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            query = new { type = "string", description = "Text or identifier to search for" }
        },
        required = new[] { "query" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var query = ListDirectoryTool.ExtractStringAny(argumentsJson, "query", "pattern", "search", "q") ?? string.Empty;
        var hits = await _workspaceService.SearchInWorkspaceAsync(context.WorkspacePath, query, 40, ct);
        if (hits.Count == 0)
        {
            return new ToolExecutionResult(true, true, $"No matches found for '{query}'.");
        }
        var lines = hits.Select(h => $"{h.RelativePath}:{h.LineNumber}: {h.LinePreview}");
        return new ToolExecutionResult(true, true, string.Join("\n", lines));
    }
}
