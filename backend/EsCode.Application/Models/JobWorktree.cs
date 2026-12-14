namespace EsCode.Application.Models;

/// <summary>
/// What is recorded about a job's worktree. Git is never left to discover the repository from inside the worktree
/// (the agent can write there): every call uses <see cref="GitDir"/> and <see cref="WorktreePath"/> explicitly.
/// </summary>
/// <param name="BaseCommit">The commit the job started from: <c>.gitattributes</c> lines already there are the user's own.</param>
public sealed record JobWorktree(string RepositoryRoot, string WorktreePath, string GitDir, string BaseCommit);
