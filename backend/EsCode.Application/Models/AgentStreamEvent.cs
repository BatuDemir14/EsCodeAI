using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record AgentStreamEvent(
    string Type, // session, reasoning, delta, tool_start, tool_result, diff_created, terminal_approval, subagent, usage, retrying, notice, thinking_unsupported, compaction_start, compaction, compaction_failed, checkpoint, todos, hook, error, done
    string? Text = null,
    ToolExecutionRecord? Tool = null,
    PendingDiffChange? Diff = null,
    AgentJob? SubAgent = null,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    string? MessageId = null,
    PendingTerminalApprovalDto? Approval = null,
    AgentErrorInfo? Error = null,
    AgentRetryInfo? Retry = null,
    // usage: parts of PromptTokens served from / written to the provider's prompt cache.
    int? CacheReadTokens = null,
    int? CacheCreationTokens = null,
    // usage: estimated USD cost of the turn; null when the model's price is unknown.
    decimal? EstimatedCostUsd = null,
    // compaction: the stored summary and the ids of the messages it replaced.
    ChatCompactionResult? Compaction = null,
    // usage: input tokens of the latest model request and the input budget they are measured against.
    int? ContextUsedTokens = null,
    int? ContextLimitTokens = null,
    // checkpoint: the snapshot taken before this turn's user message (MessageId) was processed.
    Checkpoint? Checkpoint = null,
    // done: why the turn was stopped early (see TurnStopReasons); null when it ended on its own.
    string? StopReason = null,
    // todos: the agent's whole to-do list after an accepted update_todos call.
    IReadOnlyList<TodoItem>? Todos = null,
    // hook: one finished run of a user-defined hook (issue #16), shown as one line in the chat.
    HookRunInfo? Hook = null);
