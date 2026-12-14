namespace EsCode.Application.Models;

/// <summary>A worktree created for a job: its folder, its new branch and the commit it starts from.</summary>
public sealed record WorktreeCreation(string WorktreePath, string BranchName, string BaseCommit);
