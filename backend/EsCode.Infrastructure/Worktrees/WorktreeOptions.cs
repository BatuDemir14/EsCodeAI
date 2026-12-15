namespace EsCode.Infrastructure.Worktrees;

/// <summary>How background-job worktrees are managed. Hosts and tests may replace the instance.</summary>
public sealed class WorktreeOptions
{
    public string GitExecutable { get; init; } = "git";

    /// <summary>Limit of an ordinary Git call (status, rev-parse, commit, merge).</summary>
    public TimeSpan GitTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Limit of a call that writes a whole working tree (<c>worktree add</c>, <c>worktree remove</c>).</summary>
    public TimeSpan CheckoutTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Largest file version returned for review.</summary>
    public int MaxReviewFileBytes { get; init; } = 2 * 1024 * 1024;
}
