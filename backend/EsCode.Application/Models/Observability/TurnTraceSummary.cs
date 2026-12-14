namespace EsCode.Application.Models.Observability;

/// <summary>One row of a session's trace list.</summary>
public sealed record TurnTraceSummary(
    string Id,
    string UserMessageId,
    string? AssistantMessageId,
    DateTime StartedAtUtc,
    long DurationMs,
    string Outcome,
    string? StopReason,
    string ModelId,
    int ModelCallCount,
    int ToolCallCount,
    int PromptTokens,
    int CompletionTokens,
    decimal? EstimatedCostUsd);
