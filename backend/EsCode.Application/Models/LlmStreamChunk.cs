using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record LlmStreamChunk(
    string? ContentDelta = null,
    string? ReasoningDelta = null,
    LlmToolCall? CompletedToolCall = null,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    string? FinishReason = null,
    LlmRetryNotice? Retry = null,
    LlmStreamNotice? Notice = null);
