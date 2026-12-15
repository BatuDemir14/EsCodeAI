using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

/// <summary>
/// The Git panel's bulk actions (VS Code style): several files at once, and stash management by reference. Every path
/// is checked to be inside <c>workspaceRoot</c>; a path outside it throws <see cref="ArgumentException"/>.
/// </summary>
public interface IGitBatchService
{
    Task<(bool Success, string Output)> StagePathsAsync(string workspaceRoot, IReadOnlyList<string> paths, CancellationToken ct = default);
    Task<(bool Success, string Output)> UnstagePathsAsync(string workspaceRoot, IReadOnlyList<string> paths, CancellationToken ct = default);
    Task<(bool Success, string Output)> UnstageAllAsync(string workspaceRoot, CancellationToken ct = default);

    /// <summary>
    /// Discards the working-tree changes of <paramref name="paths"/>: tracked files go back to their staged (index)
    /// version, untracked ones are deleted, but only when <paramref name="deleteUntracked"/> is set (otherwise skipped).
    /// </summary>
    Task<(bool Success, string Output)> DiscardPathsAsync(string workspaceRoot, IReadOnlyList<string> paths, bool deleteUntracked, CancellationToken ct = default);

    /// <summary><c>git stash push -u [-m message] -- paths</c>: only these files (untracked ones included) are stashed.</summary>
    Task<(bool Success, string Output)> StashPathsAsync(string workspaceRoot, IReadOnlyList<string> paths, string? message, CancellationToken ct = default);
    Task<IReadOnlyList<GitStashEntry>> ListStashesAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> ApplyStashAsync(string workspaceRoot, string stashRef, CancellationToken ct = default);
    Task<(bool Success, string Output)> PopStashAsync(string workspaceRoot, string stashRef, CancellationToken ct = default);
    Task<(bool Success, string Output)> DropStashAsync(string workspaceRoot, string stashRef, CancellationToken ct = default);
}
