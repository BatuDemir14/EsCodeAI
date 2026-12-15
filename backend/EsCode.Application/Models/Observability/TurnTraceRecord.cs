namespace EsCode.Application.Models.Observability;

/// <summary>
/// The stored trace of one chat turn: every model call (with what its request carried), every tool call, the
/// events in between and how the turn ended. It holds token counts, durations, decisions and short previews,
/// never the full prompt; the full request text is kept apart and only when the user turned that on.
/// </summary>
public sealed class TurnTraceRecord
{
    /// <summary>Version of this shape; raised when a field changes meaning.</summary>
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SessionId { get; set; } = string.Empty;
    public string UserMessageId { get; set; } = string.Empty;
    public string? AssistantMessageId { get; set; }

    public DateTime StartedAtUtc { get; set; }
    public long DurationMs { get; set; }

    public string ModeId { get; set; } = string.Empty;


    /// <summary>Permission mode the turn ran in (issue #55): ask, accept_edits or auto; null in older traces.</summary>

    public string? PermissionMode { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string ProviderKind { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;

    /// <summary><c>completed</c>, <c>cancelled</c>, <c>error</c>, <c>blocked</c> or <c>interrupted</c>.</summary>
    public string Outcome { get; set; } = "interrupted";

    /// <summary>Why the turn was stopped early (see <c>TurnStopReasons</c>); null when it ended on its own.</summary>
    public string? StopReason { get; set; }
    public string? ErrorKind { get; set; }
    public string? ErrorMessage { get; set; }

    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int CacheReadTokens { get; set; }
    public int CacheWriteTokens { get; set; }
    public decimal? EstimatedCostUsd { get; set; }
    public int ContextLimitTokens { get; set; }

    public List<ModelCallTrace> ModelCalls { get; set; } = [];
    public List<ToolCallTrace> ToolCalls { get; set; } = [];
    public List<TurnTraceEvent> Events { get; set; } = [];

    /// <summary>True when the full request text of the model calls was stored for debugging.</summary>
    public bool RequestTextStored { get; set; }
}
