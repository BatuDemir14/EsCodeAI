using System.Text.Json.Serialization;

namespace EsCode.Application.Models;

/// <summary>Result of a restore.</summary>
/// <param name="Roots">The files that were changed, per root; equal to the preview taken at the same moment.</param>
/// <param name="UndoCheckpointId">Checkpoint of the state right before the restore; restoring it undoes the restore. Null when no file changed.</param>
/// <param name="DeletedMessageIds">"Files + chat" only: messages removed from the session.</param>
/// <param name="ReactivatedMessageIds">"Files + chat" only: messages that are sent to the model again because the summary covering them was removed.</param>
/// <param name="RestoredPrompt">"Files + chat" only: text of the removed user message, so it can be edited and sent again.</param>
/// <param name="CancelledDiffIds">Pending diff records created after the checkpoint that were cancelled.</param>
public sealed record CheckpointRestoreResult(
    [property: JsonConverter(typeof(JsonStringEnumConverter<CheckpointOutcome>))] CheckpointOutcome Status,
    string? Message = null,
    IReadOnlyList<CheckpointRootChanges>? Roots = null,
    string? UndoCheckpointId = null,
    IReadOnlyList<string>? DeletedMessageIds = null,
    IReadOnlyList<string>? ReactivatedMessageIds = null,
    string? RestoredPrompt = null,
    IReadOnlyList<string>? CancelledDiffIds = null)
{
    public bool IsRestored => Status == CheckpointOutcome.Ok;
}
