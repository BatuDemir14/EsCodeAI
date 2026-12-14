namespace EsCode.Domain.Entities;

/// <summary>
/// The state of every root of a workspace at one moment, kept in shadow Git repositories outside the project.
/// A <see cref="TurnKind"/> checkpoint is taken before a user message is processed; a
/// <see cref="PreRestoreKind"/> checkpoint is taken right before a restore so the restore can be undone.
/// </summary>
public sealed class Checkpoint
{
    public const string TurnKind = "turn";
    public const string PreRestoreKind = "pre-restore";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SessionId { get; set; } = string.Empty;
    /// <summary>The user message the checkpoint precedes; for a pre-restore checkpoint, the message that was restored to.</summary>
    public string MessageId { get; set; } = string.Empty;
    public string? WorkspaceId { get; set; }
    public string Kind { get; set; } = TurnKind;
    /// <summary>Commit of the first root; every root's commit is in <see cref="Roots"/>.</summary>
    public string CommitHash { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    /// <summary>Files in the snapshot, summed over all roots.</summary>
    public int FileCount { get; set; }
    public List<CheckpointRoot> Roots { get; set; } = new();
}
