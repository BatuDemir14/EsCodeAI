using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent.Compaction;

/// <summary>The oldest part of a conversation that a summary may replace.</summary>
/// <param name="Messages">Conversation messages to summarise, oldest first; never includes a summary.</param>
/// <param name="PreviousSummary">The summary currently in effect, which the new one absorbs; null when there is none.</param>
public sealed record CompactionRange(IReadOnlyList<ChatMessage> Messages, ChatMessage? PreviousSummary)
{
    public static CompactionRange Empty { get; } = new(Array.Empty<ChatMessage>(), null);

    public bool IsEmpty => Messages.Count == 0;
}
