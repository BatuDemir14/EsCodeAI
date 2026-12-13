using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

public sealed class GitDiffTool : IToolHandler
{
    private readonly IGitService _gitService;
    public GitDiffTool(IGitService gitService) => _gitService = gitService;

    public string Name => "git_diff";
    public string Description => "View git diff of uncommitted changes in the workspace or for a specific file.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.GitRead;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "Optional relative file path" }
        }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var path = ListDirectoryTool.ExtractStringAny(argumentsJson, "path", "file_path", "filePath");
        var diff = await _gitService.GetDiffAsync(context.WorkspacePath, path, staged: false, ct);
        return new ToolExecutionResult(true, true, string.IsNullOrWhiteSpace(diff) ? "(no unstaged diff)" : diff);
    }
}
