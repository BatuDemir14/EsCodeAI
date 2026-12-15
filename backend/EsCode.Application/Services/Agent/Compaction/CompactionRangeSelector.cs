using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent.Compaction;

/// <summary>Picks which stored messages a summary may replace. Pure: no I/O, no token counting.</summary>
public static class CompactionRangeSelector
{
    /// <summary>The newest conversation messages are always sent verbatim.</summary>
    public const int DefaultKeepRecent = 6;

    /// <summary>
    /// Returns the oldest messages that are still sent to the model, minus the newest
    /// <paramref name="keepRecent"/>. The part that stays always starts with a user message, so an assistant
    /// message is never separated from the request it answers and a tool call is never separated from its
    /// result (both sit between two user messages). Keeping more than <paramref name="keepRecent"/> messages
    /// is preferred over cutting inside a turn.
    /// </summary>
    public static CompactionRange Select(IReadOnlyList<ChatMessage> messages, int keepRecent = DefaultKeepRecent)
    {
        var live = messages.Where(m => !m.IsCompacted).ToList();
        var previousSummary = live.LastOrDefault(IsSummary);
        var conversation = live.Where(m => !IsSummary(m)).ToList();

        int cut = conversation.Count - Math.Max(0, keepRecent);
        while (cut > 0 && !StartsATurn(conversation[cut]))
        {
            cut--;
        }

        return cut <= 0
            ? CompactionRange.Empty
            : new CompactionRange(conversation.Take(cut).ToList(), previousSummary);
    }

    public static bool IsSummary(ChatMessage message) =>
        string.Equals(message.Role, ChatMessage.SummaryRole, StringComparison.Ordinal);

    private static bool StartsATurn(ChatMessage message) =>
        string.Equals(message.Role, "user", StringComparison.Ordinal);
}
