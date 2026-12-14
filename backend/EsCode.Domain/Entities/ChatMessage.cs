using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class ChatMessage
{
    /// <summary>Role of a message that replaces older, compacted messages in what is sent to the model.</summary>
    public const string SummaryRole = "summary";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SessionId { get; set; } = string.Empty;
    public string Role { get; set; } = "user"; // user, assistant, system, tool, summary
    public string Content { get; set; } = string.Empty;
    public string? ReasoningContent { get; set; }
    public string ModeId { get; set; } = "agent";
    public string? ModelId { get; set; }
    public List<ToolExecutionRecord> ToolCalls { get; set; } = new();
    public List<PendingDiffChange> CreatedDiffs { get; set; } = new();
    public List<string> ContextReferences { get; set; } = new();
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }

    /// <summary>Part of <see cref="PromptTokens"/> that the provider served from its prompt cache.</summary>
    public int CacheReadTokens { get; set; }

    /// <summary>Part of <see cref="PromptTokens"/> that the provider wrote to its prompt cache.</summary>
    public int CacheCreationTokens { get; set; }

    /// <summary>Estimated cost of the turn in USD; null when the model has no known price.</summary>
    public decimal? EstimatedCostUsd { get; set; }
    public int DurationSeconds { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>True once a summary covers this message: it stays stored and visible but is no longer sent to the model.</summary>
    public bool IsCompacted { get; set; }

    /// <summary>For a summary: how many conversation messages it replaced (earlier summaries it absorbed included).</summary>
    public int CompactedMessageCount { get; set; }

    /// <summary>For a summary: files changed in the part it replaced, taken from the stored diffs (not from the model).</summary>
    public List<string> CompactedFiles { get; set; } = new();

    /// <summary>For a summary: when it was made. Its <see cref="CreatedAtUtc"/> only places it in the conversation.</summary>
    public DateTime? CompactedAtUtc { get; set; }

    /// <summary>Input tokens of the last model request of the turn (or the estimate after a manual compaction); null when unknown.</summary>
    public int? ContextUsedTokens { get; set; }

    /// <summary>Input token budget <see cref="ContextUsedTokens"/> is measured against.</summary>
    public int? ContextLimitTokens { get; set; }

    /// <summary>
    /// For a user message that invoked a slash command: the expanded text the model received. <see cref="Content"/>
    /// keeps what the user typed (e.g. <c>/fix-tests api</c>), which is what the chat shows. Null otherwise.
    /// </summary>
    public string? ExpandedContent { get; set; }

    /// <summary>
    /// For an assistant message: the agent's to-do list as it stood at the end of the turn, when the turn
    /// changed it (<c>update_todos</c>); null when the turn left it alone. The session's current list is the
    /// one on the latest message that has one.
    /// </summary>
    public List<TodoItem>? Todos { get; set; }
}
