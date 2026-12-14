using EsCode.Domain.Entities;

namespace EsCode.Application.Models;

/// <summary>
/// The real difference between the workspace now and a checkpoint: exactly what a restore started now would change.
/// </summary>
/// <param name="MessagesToDelete">Messages the "files + chat" option deletes (the checkpoint's message and everything after it).</param>
/// <param name="PendingDiffsToCancel">Pending diff records created after the checkpoint; a restore cancels them.</param>
/// <param name="ChatRestoreAvailable">False for a pre-restore checkpoint, which only restores files.</param>
public sealed record CheckpointPreview(
    Checkpoint Checkpoint,
    IReadOnlyList<CheckpointRootChanges> Roots,
    int MessagesToDelete,
    int PendingDiffsToCancel,
    bool ChatRestoreAvailable);
