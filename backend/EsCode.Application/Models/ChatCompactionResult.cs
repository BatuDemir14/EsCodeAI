using System.Text.Json.Serialization;
using EsCode.Domain.Entities;

namespace EsCode.Application.Models;

/// <summary>Result of a compaction; also the payload of the <c>compaction</c> SSE event and of the compact endpoint.</summary>
/// <param name="Summary">The stored summary message (with the tokens and estimated cost of the call that wrote it).</param>
/// <param name="CompactedMessageIds">Messages now marked as compacted: still stored, no longer sent to the model.</param>
/// <param name="Message">Short user-facing text when nothing was compacted.</param>
/// <param name="ContextUsedTokens">Manual compaction only: estimated input tokens of the next request; null when unknown.</param>
public sealed record ChatCompactionResult(
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChatCompactionStatus>))] ChatCompactionStatus Status,
    ChatMessage? Summary = null,
    IReadOnlyList<string>? CompactedMessageIds = null,
    string? Message = null,
    int? ContextUsedTokens = null,
    int? ContextLimitTokens = null)
{
    public bool IsCompacted => Status == ChatCompactionStatus.Compacted;
}
