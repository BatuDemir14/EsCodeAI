using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Tools;

public sealed class GitStatusTool : IToolHandler
{
    private readonly IGitService _gitService;
    public GitStatusTool(IGitService gitService) => _gitService = gitService;

    public string Name => "git_status";
    public string Description =>
        "Inspect Git branch and modified/staged files. Each workspace root is its own repository: " +
        "pass `root` for one root, or omit it for a summary of every root.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.GitRead;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            root = new { type = "string", description = GitToolRoots.RootParameterDescription }
        }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var roots = context.Workspace.Roots;
        var rootName = GitToolRoots.RequestedRootName(argumentsJson);
        if (rootName is not null)
        {
            if (!GitToolRoots.TryFind(context, rootName, out var root, out var error))
            {
                return new ToolExecutionResult(true, false, error);
            }
            return new ToolExecutionResult(true, true, await DescribeRootAsync(root, ct));
        }

        if (roots.Count <= 1)
        {
            return new ToolExecutionResult(true, true, await DescribeSingleAsync(context.WorkspacePath, ct));
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Git status of {roots.Count} workspace roots (each root is a separate repository):");
        foreach (var root in roots)
        {
            sb.AppendLine();
            sb.Append(await DescribeRootAsync(root, ct));
        }
        return new ToolExecutionResult(true, true, sb.ToString());
    }

    /// <summary>The original single-folder output.</summary>
    private async Task<string> DescribeSingleAsync(string folder, CancellationToken ct)
    {
        var st = await _gitService.GetStatusAsync(folder, ct);
        if (st.Error is not null) return st.Error;
        if (!st.IsGitRepo)
        {
            return "Workspace is not currently a Git repository.";
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Branch: {st.CurrentBranch}");
        AppendChanges(sb, st);
        return sb.ToString();
    }

    private async Task<string> DescribeRootAsync(WorkspaceRoot root, CancellationToken ct)
    {
        var st = await _gitService.GetStatusAsync(root.Path, ct);
        var sb = new StringBuilder();
        if (st.Error is not null) return $"Root: {root.Name}: {st.Error}\n";
        if (!st.IsGitRepo)
        {
            sb.AppendLine($"Root: {root.Name} (not a Git repository)");
            return sb.ToString();
        }

        sb.AppendLine($"Root: {root.Name}");
        sb.AppendLine($"Branch: {st.CurrentBranch}");
        AppendChanges(sb, st);
        return sb.ToString();
    }

    private static void AppendChanges(StringBuilder sb, GitStatusSummary st)
    {
        sb.AppendLine("Changed Files:");
        if (st.Changes.Count == 0) sb.AppendLine("  (working tree clean)");
        foreach (var c in st.Changes)
        {
            sb.AppendLine($"  {c.DisplayStatus} {c.RelativePath}");
        }
    }
}
