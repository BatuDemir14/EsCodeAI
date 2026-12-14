using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Checkpoints;

/// <summary>What rewinding a chat to a checkpoint does to the stored messages.</summary>
/// <param name="Deleted">The checkpoint's user message and everything after it, summaries included.</param>
/// <param name="Reactivated">Kept messages whose compaction flag is cleared because the summary that covered them is deleted.</param>
/// <param name="RestoredPrompt">Text of the deleted user message; null when it was never stored.</param>
public sealed record ChatRewindPlan(
    IReadOnlyList<ChatMessage> Deleted,
    IReadOnlyList<ChatMessage> Reactivated,
    string? RestoredPrompt)
{
    public static ChatRewindPlan Empty { get; } = new([], [], null);
}
