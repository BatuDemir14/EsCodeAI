using System.Text;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent;

/// <summary>System prompt text that tells the model which roots are open and how to address files in them.</summary>
public static class WorkspacePromptSection
{
    /// <summary>Empty for a workspace with fewer than two roots: plain relative paths keep working there.</summary>
    public static string Build(Workspace workspace)
    {
        if (workspace.Roots.Count < 2) return string.Empty;

        var first = workspace.Roots[0].Name;
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("## Workspace Roots");
        sb.AppendLine($"This workspace ('{workspace.Name}') has {workspace.Roots.Count} project roots open:");
        foreach (var root in workspace.Roots)
        {
            sb.AppendLine($"- {root.Name}: {root.Path}");
        }
        sb.AppendLine("Addressing rule: every file tool path must be `rootName:relative/path` " +
                      $"(e.g. `{first}:src/app.cs`). A relative path without a root name is rejected as ambiguous, " +
                      "and a path may never leave its root (`..` outside the root is rejected).");
        sb.AppendLine("`list_directory` without a path lists the roots; `search_code` searches every root unless `path` names one.");
        sb.AppendLine($"`run_terminal` runs in the first root (`{first}`) unless you pass `root` with another root name.");
        return sb.ToString();
    }
}
