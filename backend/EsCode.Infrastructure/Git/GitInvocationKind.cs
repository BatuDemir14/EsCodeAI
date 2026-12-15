namespace EsCode.Infrastructure.Git;

/// <summary>Who a git invocation is for (issue #52); decides which of the <see cref="SafeGitInvocation"/> overrides apply.</summary>
internal enum GitInvocationKind
{
    /// <summary>
    /// Reads (status, diff, log, show, branch listing, status-all), everything the agent triggers and background work:
    /// every override, including an empty <c>core.hooksPath</c>, so no repository hook can run.
    /// </summary>
    Hardened = 0,

    /// <summary>
    /// A write the HUMAN started from the Git panel/API (commit, push, pull, checkout, stash, stage …): behaves like
    /// normal git, so the repository's hooks (husky pre-commit, commit-msg, pre-push …) run. fsmonitor, external diff
    /// and the pager stay neutralised.
    /// </summary>
    UserWrite = 1
}
