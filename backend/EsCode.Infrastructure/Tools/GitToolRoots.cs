using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Tools;

/// <summary>Picks the workspace root a Git tool call is about.</summary>
internal static class GitToolRoots
{
    public const string RootParameterDescription =
        "Optional name of the workspace root (project) to inspect. Without it every root is reported.";

    /// <summary>The value of the <c>root</c> argument, or null when the call names no root.</summary>
    public static string? RequestedRootName(string argumentsJson)
    {
        var name = ListDirectoryTool.ExtractStringAny(argumentsJson, "root", "rootName", "root_name")?.Trim().TrimEnd(':');
        return string.IsNullOrEmpty(name) ? null : name;
    }

    /// <summary>False, with a message for the model, when the workspace has no root of that name.</summary>
    public static bool TryFind(ToolExecutionContext context, string rootName, out WorkspaceRoot root, out string error)
    {
        var found = context.Workspace.FindRootByName(rootName);
        root = found ?? new WorkspaceRoot();
        error = found is null
            ? $"Parameter error: unknown workspace root '{rootName}'. Open roots: {string.Join(", ", context.Workspace.Roots.Select(r => r.Name))}."
            : string.Empty;
        return found is not null;
    }
}
