using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>Closes pending diff records that a checkpoint restore made stale.</summary>
public interface IPendingDiffCanceller
{
    /// <summary>
    /// Pending diffs of the given roots that were created (or last re-proposed) at or after <paramref name="sinceUtc"/>.
    /// </summary>
    Task<List<PendingDiffChange>> GetPendingSinceAsync(IReadOnlyCollection<string> workspaceRoots, DateTime sinceUtc, CancellationToken ct = default);

    /// <summary>
    /// Closes those diffs as rejected without touching the files: the restore has already put the files back, so
    /// the records no longer describe the disk. Returns the cancelled diffs.
    /// </summary>
    Task<List<PendingDiffChange>> CancelPendingSinceAsync(IReadOnlyCollection<string> workspaceRoots, DateTime sinceUtc, CancellationToken ct = default);
}
