using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record AgentStreamEvent(
    string Type, // session, reasoning, delta, tool_start, tool_result, diff_created, terminal_approval, subagent, usage, retrying, notice, error, done
    string? Text = null,
    ToolExecutionRecord? Tool = null,
    PendingDiffChange? Diff = null,
    AgentJob? SubAgent = null,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    string? MessageId = null,
    PendingTerminalApprovalDto? Approval = null,
    AgentErrorInfo? Error = null,
    AgentRetryInfo? Retry = null);
