namespace EsCode.Application.Models;

/// <summary>
/// Inline completion usage since the backend started, kept apart from chat usage.
/// <see cref="EstimatedCostUsd"/> sums only calls whose model price is known; <see cref="UnpricedCalls"/> counts the rest.
/// </summary>
public sealed record InlineCompletionUsage(
    int Requests,
    int Failures,
    long PromptTokens,
    long CompletionTokens,
    decimal EstimatedCostUsd,
    int UnpricedCalls);
