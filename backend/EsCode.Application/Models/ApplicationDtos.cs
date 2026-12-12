using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record LlmChatMessage(
    string Role,
    string Content,
    string? ToolCallId = null,
    string? Name = null,
    List<LlmToolCall>? ToolCalls = null);

public sealed record LlmToolCall(
    string Id,
    string Name,
    string ArgumentsJson);

public sealed record LlmToolDefinition(
    string Name,
    string Description,
    object ParametersSchema);

public sealed record LlmCompletionRequest(
    LlmProviderConfig Provider,
    string ApiKeyPlaintext,
    string ModelId,
    List<LlmChatMessage> Messages,
    List<LlmToolDefinition>? Tools,
    double Temperature = 0.2,
    int MaxTokens = 4096);

public sealed record LlmStreamChunk(
    string? ContentDelta = null,
    string? ReasoningDelta = null,
    LlmToolCall? CompletedToolCall = null,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    string? FinishReason = null);

public sealed record ToolExecutionContext(
    string WorkspacePath,
    ModeProfile ActiveMode,
    AppSettings Settings,
    string? SessionId = null);

public sealed record ToolExecutionResult(
    bool Allowed,
    bool Success,
    string Output,
    PendingDiffChange? CreatedDiff = null);

public sealed record ChatTurnRequest(
    string SessionId,
    string UserPrompt,
    string ModeId,
    string? ProviderId,
    string? ModelId,
    string WorkspacePath,
    string? ActiveFilePath = null,
    string? ActiveFileContent = null,
    string? SelectedCode = null,
    List<string>? AttachedFiles = null);

public sealed record InlineEditRequest(
    string WorkspacePath,
    string RelativeFilePath,
    string SelectedCode,
    string FullFileContent,
    string Instruction,
    string? ProviderId = null,
    string? ModelId = null);

public sealed record InlineEditResponse(
    bool Success,
    string ReplacementCode,
    string Explanation,
    string? Error = null);

public sealed record AgentStreamEvent(
    string Type, // session, reasoning, delta, tool_start, tool_result, diff_created, subagent, usage, error, done
    string? Text = null,
    ToolExecutionRecord? Tool = null,
    PendingDiffChange? Diff = null,
    AgentJob? SubAgent = null,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    string? MessageId = null);
