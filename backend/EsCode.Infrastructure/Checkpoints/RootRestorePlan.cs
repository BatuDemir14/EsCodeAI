using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Checkpoints;

/// <summary>Everything a restore does in one root, computed from the diff between two snapshots before anything is touched.</summary>
public sealed class RootRestorePlan
{
    public required CheckpointRoot Root { get; init; }
    public required ShadowRepository Repository { get; init; }
    /// <summary>Snapshot of the state the restore starts from.</summary>
    public required string FromCommit { get; init; }
    public required string ToCommit { get; init; }
    public List<PlannedFile> Files { get; } = new();
    public List<CheckpointSkippedFile> Skipped { get; } = new();

    public CheckpointRootChanges ToChanges() => new(
        Root.RootName,
        Root.RootPath,
        Files.Select(f => new CheckpointFileChange(f.Path, f.Change)).OrderBy(f => f.Path, StringComparer.Ordinal).ToList(),
        Skipped.OrderBy(s => s.Path, StringComparer.Ordinal).ToList());
}
