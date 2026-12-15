namespace EsCode.Infrastructure.Git;

/// <summary>
/// A repository found by <see cref="GitRepositoryLocator"/>: its git directory, the common directory that holds the
/// shared config (differs for a linked worktree) and the work tree.
/// </summary>
internal sealed record GitRepositoryLocation(string GitDir, string CommonDir, string WorkTree);
