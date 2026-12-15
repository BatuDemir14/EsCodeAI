namespace EsCode.Infrastructure.Worktrees;

/// <summary>Git could not be run for a worktree operation (missing, or out of time).</summary>
public sealed class WorktreeGitException : Exception
{
    public WorktreeGitException(string message)
        : base(message)
    {
    }

    public WorktreeGitException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
