namespace EsCode.Domain.Enums;

/// <summary>What the user decided about the result of a worktree job.</summary>
public enum JobReviewState
{
    /// <summary>Not decided yet (or the job is still running).</summary>
    Open = 0,

    /// <summary>Merged into the user's current branch; worktree and branch removed.</summary>
    Merged = 1,

    /// <summary>The branch was kept for the user; only the worktree was removed.</summary>
    KeptAsBranch = 2,

    /// <summary>Thrown away: worktree and branch removed.</summary>
    Discarded = 3
}
