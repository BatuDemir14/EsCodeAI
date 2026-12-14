using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>Finds the project rule files (AGENTS.md, CLAUDE.md, ...) of a workspace.</summary>
public interface IProjectRulesLoader
{
    /// <summary>
    /// Reads the rule files of every root, in root order. With more than one root each file is labelled with
    /// its root's directory name. Never throws for unreadable or missing files.
    /// </summary>
    ProjectRules Load(IReadOnlyList<string> workspaceRoots);
}
