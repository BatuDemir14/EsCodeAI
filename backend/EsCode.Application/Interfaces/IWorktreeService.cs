using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Git worktrees for background jobs. Worktrees live under the app data directory, never inside the user's folder,
/// each on a new branch of its own; the user's current branch, index and working tree are never touched except by
/// <see cref="MergeAsync"/>, which only runs on an explicit user action. Nothing is pushed and no remote is used.
/// </summary>
public interface IWorktreeService
{
    /// <summary>Folder under which every worktree of ours lives.</summary>
    string WorktreesDirectory { get; }

    /// <summary>Checks that the root is a non-bare Git repository with a commit and no merge, rebase or similar in progress.</summary>
    Task<WorktreeInspection> InspectAsync(string rootPath, CancellationToken ct = default);

    /// <summary>Creates the job's worktree from <see cref="WorktreeInspection.HeadCommit"/> on a new <c>escode/…</c> branch.</summary>
    Task<WorktreeCreation> CreateAsync(WorktreeInspection repository, string jobId, string shortName, CancellationToken ct = default);

    /// <summary>
    /// Commits every change in the worktree to its branch; returns the branch tip (unchanged when there was nothing to
    /// commit). Throws <see cref="WorktreeSafetyException"/> when the worktree's <c>.git</c> pointer was changed or its
    /// <c>.gitattributes</c> name drivers the user's configuration does not define.
    /// </summary>
    Task<string> CommitAllAsync(JobWorktree worktree, string message, CancellationToken ct = default);

    /// <summary>Files that differ between the two commits.</summary>
    Task<IReadOnlyList<JobFileChange>> GetChangesAsync(string repositoryRoot, string baseCommit, string tipCommit, CancellationToken ct = default);

    /// <summary>A file's content at both commits.</summary>
    Task<JobFileVersions> GetFileVersionsAsync(string repositoryRoot, string baseCommit, string tipCommit, string path, CancellationToken ct = default);

    /// <summary>
    /// Merges <paramref name="branchName"/> into the branch checked out in <paramref name="rootPath"/> (no fast-forward,
    /// or a squash commit). Refused unless the working tree has no uncommitted changes to tracked files and the branch tip
    /// is still <paramref name="expectedTip"/>; a conflict is aborted and reported, leaving the repository as it was.
    /// </summary>
    Task<JobMergeResult> MergeAsync(string rootPath, string branchName, string expectedTip, bool squash, string message, CancellationToken ct = default);

    /// <summary>Same check as before a commit, for the files of a commit (an agent may have committed itself): null when safe, else why not.</summary>
    Task<string?> FindUnsafeAttributesAsync(string repositoryRoot, string baseCommit, string commit, CancellationToken ct = default);

    /// <summary>Removes one of our worktrees (and its folder). Returns an error message, or null.</summary>
    Task<string?> RemoveWorktreeAsync(string repositoryRoot, string worktreePath, CancellationToken ct = default);

    /// <summary>Deletes one of our <c>escode/</c> branches. Returns an error message, or null.</summary>
    Task<string?> DeleteBranchAsync(string repositoryRoot, string branchName, CancellationToken ct = default);

    /// <summary>
    /// Removes worktree folders of ours that no job owns any more; returns how many were removed. Git is only asked to
    /// drop a worktree's entry in one of <paramref name="knownRepositoryRoots"/>; otherwise only the folder is deleted.
    /// </summary>
    Task<int> RemoveOrphansAsync(
        IReadOnlyCollection<string> ownedWorktreePaths,
        IReadOnlyCollection<string> knownRepositoryRoots,
        CancellationToken ct = default);
}
