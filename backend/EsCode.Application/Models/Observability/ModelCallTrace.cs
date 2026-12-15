namespace EsCode.Application.Models.Observability;

/// <summary>One request to the model within a turn.</summary>
public sealed class ModelCallTrace
{
    public int Index { get; set; }

    /// <summary><c>tool_loop</c> (a round of the agent loop) or <c>follow_up</c> (a tool-less closing call).</summary>
    public string Kind { get; set; } = "tool_loop";

    public string ProviderId { get; set; } = string.Empty;
    public string ProviderKind { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;

    /// <summary>Milliseconds from the start of the turn.</summary>
    public long StartOffsetMs { get; set; }
    public long DurationMs { get; set; }

    /// <summary>Milliseconds until the first streamed piece (text, reasoning or tool call); null when none arrived.</summary>
    public long? FirstByteMs { get; set; }

    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int CacheReadTokens { get; set; }
    public int CacheWriteTokens { get; set; }

    /// <summary>True when the provider reported no usage and the token counts are the app's estimate.</summary>
    public bool TokensEstimated { get; set; }

    /// <summary>Estimated USD cost of this call; null when the model's price is unknown.</summary>
    public decimal? EstimatedCostUsd { get; set; }

    public List<RetryTrace> Retries { get; set; } = [];

    /// <summary>Degraded request shapes the client fell back to (e.g. <c>text_tool_protocol</c>, <c>thinking_unsupported</c>).</summary>
    public List<string> Fallbacks { get; set; } = [];

    /// <summary>How the call ended: <c>text</c>, <c>tool_calls</c>, <c>error</c> or <c>cancelled</c>.</summary>
    public string Outcome { get; set; } = "text";

    public int ToolCallsRequested { get; set; }
    public string? ErrorKind { get; set; }
    public string? ErrorMessage { get; set; }

    /// <summary>What the request carried; null for calls that were not measured.</summary>
    public ContextBreakdown? Context { get; set; }

    /// <summary>True when the full request text of this call was stored (opt-in debugging setting).</summary>
    public bool RequestTextStored { get; set; }
}
