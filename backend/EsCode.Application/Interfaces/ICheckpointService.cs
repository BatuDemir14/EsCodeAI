using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Workspace checkpoints: a snapshot before every user message, kept in shadow Git repositories outside the
/// project (the project's own <c>.git</c> is never read or written), and restore to such a snapshot.
/// </summary>
public interface ICheckpointService
{
    /// <summary>
    /// Snapshots every root of the workspace before a user message is processed. Never fails the turn: when the
    /// snapshot cannot be taken the result carries a notice instead. Only cancellation is thrown.
    /// </summary>
    Task<CheckpointCaptureResult> CaptureForTurnAsync(string sessionId, string messageId, Workspace workspace, CancellationToken ct = default);

    /// <summary>Null when the session does not exist.</summary>
    Task<CheckpointListResult?> ListAsync(string sessionId, CancellationToken ct = default);

    /// <summary>The files a restore would change right now, from the real difference between the workspace and the checkpoint.</summary>
    Task<CheckpointPreviewResult> PreviewAsync(string sessionId, string checkpointId, CancellationToken ct = default);

    /// <summary>
    /// Puts the files of every root back to the checkpoint, after snapshotting the current state so the restore can
    /// be undone. With <paramref name="restoreChat"/> the checkpoint's message and all later ones are deleted too.
    /// Pending diffs created after the checkpoint are cancelled. Refused while a turn runs on the session or its folders.
    /// </summary>
    Task<CheckpointRestoreResult> RestoreAsync(string sessionId, string checkpointId, bool restoreChat, CancellationToken ct = default);

    /// <summary>Removes the checkpoints of a deleted session and frees their snapshot data.</summary>
    Task DeleteForSessionAsync(string sessionId, CancellationToken ct = default);

    /// <summary>Removes checkpoints created before <paramref name="olderThanUtc"/>; returns how many were removed.</summary>
    Task<int> PruneAsync(DateTime olderThanUtc, CancellationToken ct = default);
}
