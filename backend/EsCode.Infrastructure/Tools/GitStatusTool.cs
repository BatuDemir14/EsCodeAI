using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

public sealed class GitStatusTool : IToolHandler
{
    private readonly IGitService _gitService;
    public GitStatusTool(IGitService gitService) => _gitService = gitService;

    public string Name => "git_status";
    public string Description => "Inspect Git branch, modified/staged files, and recent commits in the workspace.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.GitRead;
    public object ParametersSchema => new { type = "object", properties = new { } };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var st = await _gitService.GetStatusAsync(context.WorkspacePath, ct);
        if (!st.IsGitRepo)
        {
            return new ToolExecutionResult(true, true, "Workspace is not currently a Git repository.");
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Branch: {st.CurrentBranch}");
        sb.AppendLine("Changed Files:");
        if (st.Changes.Count == 0) sb.AppendLine("  (working tree clean)");
        foreach (var c in st.Changes)
        {
            sb.AppendLine($"  {c.DisplayStatus} {c.RelativePath}");
        }
        return new ToolExecutionResult(true, true, sb.ToString());
    }
}
