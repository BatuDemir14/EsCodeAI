using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Checkpoints;

/// <summary>Deletes checkpoint records and the refs that keep their snapshots alive in the shadow repositories.</summary>
public sealed class CheckpointCleaner
{
    private readonly ShadowRepositoryFactory _repositories;
    private readonly CheckpointRepository _store;

    public CheckpointCleaner(ShadowRepositoryFactory repositories, CheckpointRepository store)
    {
        _repositories = repositories;
        _store = store;
    }

    /// <param name="collectGarbage">Also drop the objects nothing refers to any more (slower; used by prune and session delete).</param>
    /// <param name="locksHeld">True when the caller already holds the locks of every repository involved (during a restore).</param>
    public async Task RemoveAsync(IReadOnlyCollection<Checkpoint> checkpoints, bool collectGarbage, bool locksHeld, CancellationToken ct)
    {
        if (checkpoints.Count == 0) return;
        _store.Delete(checkpoints.Select(c => c.Id));

        var touched = new Dictionary<string, ShadowRepository>(StringComparer.Ordinal);
        foreach (var checkpoint in checkpoints)
        {
            foreach (var root in checkpoint.Roots)
            {
                if (_repositories.TryOpen(root.RootPath, out _) is not { } repository) continue;
                try
                {
                    using var held = locksHeld ? null : await _repositories.LockAsync([repository], ct);
                    await repository.DeleteRefAsync(checkpoint.Id, ct);
                    touched[repository.Key] = repository;
                }
                catch (ShadowGitException)
                {
                    // The record is gone; a leftover ref only costs disk space until the next collection.
                }
            }
        }

        if (!collectGarbage) return;
        foreach (var repository in touched.Values)
        {
            try
            {
                using var held = locksHeld ? null : await _repositories.LockAsync([repository], ct);
                await repository.CollectGarbageAsync(ct);
            }
            catch (ShadowGitException)
            {
                // Retried on the next prune.
            }
        }
    }
}
