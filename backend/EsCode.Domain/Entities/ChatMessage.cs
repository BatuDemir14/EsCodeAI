using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class ChatMessage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SessionId { get; set; } = string.Empty;
    public string Role { get; set; } = "user"; // user, assistant, system, tool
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
}
