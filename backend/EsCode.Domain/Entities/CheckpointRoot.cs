namespace EsCode.Domain.Entities;

/// <summary>The snapshot of one workspace root inside a <see cref="Checkpoint"/>.</summary>
public sealed class CheckpointRoot
{
    public string? RootId { get; set; }
    public string RootName { get; set; } = string.Empty;
    /// <summary>Absolute path of the root as the workspace named it when the snapshot was taken.</summary>
    public string RootPath { get; set; } = string.Empty;
    /// <summary>Commit in the root's shadow repository that holds the snapshot.</summary>
    public string CommitHash { get; set; } = string.Empty;
    public int FileCount { get; set; }
}
