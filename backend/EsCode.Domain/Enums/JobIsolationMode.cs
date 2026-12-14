namespace EsCode.Domain.Enums;

/// <summary>Where an agent job changes files.</summary>
public enum JobIsolationMode
{
    /// <summary>In the user's own folder (chat turns, sub-agents).</summary>
    None = 0,

    /// <summary>In a Git worktree of its own, outside the user's folder, on a branch of its own.</summary>
    Worktree = 1
}
