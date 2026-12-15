namespace EsCode.Application.Models;

/// <summary>
/// A worktree created for a job: its folder, its new branch, the commit it starts from and its administrative folder
/// in the user's repository (<c>.git/worktrees/&lt;name&gt;</c>), which every later Git call for the job uses explicitly.
/// </summary>
public sealed record WorktreeCreation(string WorktreePath, string BranchName, string BaseCommit, string GitDir);
