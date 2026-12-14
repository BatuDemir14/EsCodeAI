using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Checkpoints;

/// <summary>
/// Decides which messages a "files + chat" restore deletes and how the compaction flags of the remaining
/// messages must change. Pure: no I/O.
/// </summary>
/// <remarks>
/// A summary is stored right after the last message it replaced, so every summary that survives the cut only
/// describes messages that survive too. A summary that covered the restore point lies after it and is deleted;
/// the messages it covered that stay are then no longer represented by any summary, so their flag is cleared and
/// they are sent to the model verbatim again. The newest surviving summary becomes the active one again (it may
/// have been absorbed by the deleted one); everything before it stays compacted.
/// </remarks>
public static class ChatRewindPlanner
{
    /// <param name="messages">The session's messages in stored order (oldest first).</param>
    /// <param name="messageId">The user message the checkpoint was taken before.</param>
    /// <param name="checkpointCreatedAtUtc">Used when that message was never stored (its turn failed before anything was saved).</param>
    public static ChatRewindPlan Plan(IReadOnlyList<ChatMessage> messages, string messageId, DateTime checkpointCreatedAtUtc)
    {
        int cut = IndexOf(messages, messageId);
        string? prompt = cut >= 0 ? messages[cut].Content : null;
        if (cut < 0)
        {
            cut = FirstIndexAfter(messages, checkpointCreatedAtUtc);
        }
        if (cut < 0)
        {
            return ChatRewindPlan.Empty;
        }

        var deleted = messages.Skip(cut).ToList();
        var kept = messages.Take(cut).ToList();
        int lastSummary = kept.FindLastIndex(IsSummary);

        var reactivated = new List<ChatMessage>();
        if (lastSummary >= 0 && kept[lastSummary].IsCompacted)
        {
            reactivated.Add(kept[lastSummary]);
        }
        reactivated.AddRange(kept.Skip(lastSummary + 1).Where(m => m.IsCompacted && !IsSummary(m)));

        return new ChatRewindPlan(deleted, reactivated, prompt);
    }

    private static int IndexOf(IReadOnlyList<ChatMessage> messages, string messageId)
    {
        if (string.IsNullOrEmpty(messageId)) return -1;
        for (int i = 0; i < messages.Count; i++)
        {
            if (string.Equals(messages[i].Id, messageId, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    private static int FirstIndexAfter(IReadOnlyList<ChatMessage> messages, DateTime utc)
    {
        for (int i = 0; i < messages.Count; i++)
        {
            if (messages[i].CreatedAtUtc >= utc && !IsSummary(messages[i])) return i;
        }
        return -1;
    }

    private static bool IsSummary(ChatMessage message) =>
        string.Equals(message.Role, ChatMessage.SummaryRole, StringComparison.Ordinal);
}
