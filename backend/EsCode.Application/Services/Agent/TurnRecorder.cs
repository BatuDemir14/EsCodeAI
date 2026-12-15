using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// Persists the outcome of a turn (chat messages, job status, telemetry) for every way a turn can end:
/// completed, cancelled, model stream error, or interrupted unexpectedly.
/// </summary>
public sealed class TurnRecorder
{
    private readonly IChatRepository _chatRepository;
    private readonly IMultiAgentManager _multiAgentManager;
    private readonly IAuditRepository _auditRepository;

    public TurnRecorder(IChatRepository chatRepository, IMultiAgentManager multiAgentManager, IAuditRepository auditRepository)
    {
        _chatRepository = chatRepository;
        _multiAgentManager = multiAgentManager;
        _auditRepository = auditRepository;
    }

    public async Task RecordCancelledAsync(AgentTurnState state)
    {
        if (state.FullAssistantText.Length > 0 || state.ExecutedTools.Count > 0)
        {
            var content = state.FullAssistantText.Length > 0
                ? state.FullAssistantText + "\n\n*(İşlem kullanıcı tarafından durduruldu.)*"
                : "*(İşlem kullanıcı tarafından durduruldu.)*";
            await PersistTurnPairAsync(state, BuildAssistantMessage(state, content, includeReasoning: true));
        }

        _multiAgentManager.UpdateJob(state.MainJob.Id, j =>
        {
            j.Status = AgentTaskStatus.Cancelled;
            j.CompletedAtUtc = DateTime.UtcNow;
        });
    }

    /// <summary>
    /// Only the short user message is written to the assistant message and the job; the raw provider detail
    /// travels in the <c>error</c> event and is never persisted into the conversation.
    /// </summary>
    public async Task RecordStreamErrorAsync(AgentTurnState state, AgentErrorInfo error)
    {
        if (state.ExecutedTools.Count > 0 || state.FullAssistantText.Length > 0)
        {
            var content = $"{state.FullAssistantText}\n\n*(Hata nedeniyle durdu: {error.UserMessage})*".Trim();
            await PersistTurnPairAsync(state, BuildAssistantMessage(state, content, includeReasoning: false));
        }

        _multiAgentManager.UpdateJob(state.MainJob.Id, j =>
        {
            j.Status = AgentTaskStatus.Failed;
            j.ResultSummary = error.UserMessage;
            j.CompletedAtUtc = DateTime.UtcNow;
            j.Logs.Add($"ERROR ({error.Kind}): {error.UserMessage}");
        });
    }

    /// <summary>Persists the final assistant message, closes the job and writes the telemetry audit entry.</summary>
    public async Task<ChatMessage> RecordCompletedAsync(AgentTurnState state)
    {
        state.TurnStopwatch.Stop();
        var assistantMsg = BuildAssistantMessage(
            state,
            AgentText.StripPlanMarkers(state.FullAssistantText.ToString()).TrimEnd(),
            includeReasoning: true);
        await PersistTurnPairAsync(state, assistantMsg);

        var telemetryLine =
            $"setup={state.SetupMs}ms ctx={state.ContextBuildMs}ms llm={state.TotalLlmMs}ms tools={state.TotalToolMs}ms({state.ExecutedTools.Count}) verify={state.VerificationOutcome}({state.TotalVerifyMs}ms,cycles={state.VerificationFixCycles}) loopStuck={state.StoppedByLoopGuard} tok={state.TotalPromptTokens}+{state.TotalCompletionTokens} cache={state.TotalCacheReadTokens}r/{state.TotalCacheCreationTokens}w";

        var finalJobStatus = (state.BudgetExhausted || state.StoppedByLoopGuard)
            ? AgentTaskStatus.Paused
            : (state.LastVerificationFailed ? AgentTaskStatus.WaitingForApproval : AgentTaskStatus.Completed);

        _multiAgentManager.UpdateJob(state.MainJob.Id, j =>
        {
            j.Status = finalJobStatus;
            j.TotalTokens = state.TotalPromptTokens + state.TotalCompletionTokens;
            j.CompletedAtUtc = DateTime.UtcNow;
            j.Logs.Add($"[Telemetry] {telemetryLine}");
            j.ResultSummary = state.StoppedByLoopGuard
                ? $"[Loop Stopped] {state.LoopGuard.StuckReason}"
                : (state.BudgetExhausted
                    ? "[Budget Reached] " + AgentText.TruncateShort(assistantMsg.Content, 160)
                    : (state.LastVerificationFailed
                        ? "[Verification Failed] " + AgentText.TruncateShort(assistantMsg.Content, 160)
                        : AgentText.TruncateShort(assistantMsg.Content, 200)));
        });

        await _auditRepository.LogAsync(new AuditLogEntry
        {
            Category = "Telemetry",
            Action = state.StoppedByLoopGuard
                ? "TurnLoopGuardStopped"
                : (state.BudgetExhausted
                    ? "TurnBudgetReached"
                    : (state.LastVerificationFailed ? "TurnUnverifiedChanges" : "TurnCompleted")),
            ModeId = state.Mode.Id,
            Allowed = true,
            Details = telemetryLine
        }, CancellationToken.None);

        return assistantMsg;
    }

    /// <summary>
    /// Guarantees no orphaned user message or lost tool/diff progress if the stream or a tool throws or the
    /// client disconnects mid-turn. Never throws: it runs from a finally block.
    /// </summary>
    public async Task RecoverInterruptedTurnAsync(AgentTurnState? state)
    {
        if (state is null)
        {
            return;
        }

        CloseDanglingJob(state);
        if (!state.UserMessagePersisted || state.AssistantMessagePersisted)
        {
            return;
        }

        try
        {
            state.TurnStopwatch.Stop();
            var recoveryText = state.FullAssistantText.Length > 0
                ? state.FullAssistantText.ToString().TrimEnd() + "\n\n*(İşlem beklenmedik şekilde kesildi; o ana kadar yapılan değişiklikler korundu.)*"
                : "*(İşlem beklenmedik şekilde kesildi; o ana kadar yapılan araç işlemleri ve dosya değişiklikleri aşağıda korundu.)*";

            var recovered = BuildAssistantMessage(state, recoveryText, includeReasoning: true);
            await _chatRepository.AppendMessageAsync(recovered, CancellationToken.None);
            state.Trace.AssistantMessageId = recovered.Id;
        }
        catch
        {
            // Never mask original exception inside finally
        }
    }

    /// <summary>
    /// A turn that left its loop without recording an outcome (an exception, or a client that went away)
    /// must not leave its job "Running" forever.
    /// </summary>
    private void CloseDanglingJob(AgentTurnState state)
    {
        try
        {
            if (state.MainJob is not { Status: AgentTaskStatus.Running or AgentTaskStatus.Pending } job)
            {
                return;
            }

            bool cancelled = state.WasCancelled || state.LinkedCt.IsCancellationRequested;
            _multiAgentManager.UpdateJob(job.Id, j =>
            {
                j.Status = cancelled ? AgentTaskStatus.Cancelled : AgentTaskStatus.Failed;
                j.CompletedAtUtc = DateTime.UtcNow;
                if (!cancelled)
                {
                    j.ResultSummary = "İşlem beklenmedik şekilde kesildi.";
                }
            });
        }
        catch
        {
            // Never mask original exception inside finally
        }
    }

    private async Task PersistTurnPairAsync(AgentTurnState state, ChatMessage assistantMsg)
    {
        if (!state.UserMessagePersisted)
        {
            await _chatRepository.AppendMessageAsync(state.UserMessage, CancellationToken.None);
        }
        await _chatRepository.AppendMessageAsync(assistantMsg, CancellationToken.None);
        state.Trace.AssistantMessageId = assistantMsg.Id;
        state.UserMessagePersisted = true;
        state.AssistantMessagePersisted = true;
    }

    private static ChatMessage BuildAssistantMessage(AgentTurnState state, string content, bool includeReasoning) => new()
    {
        SessionId = state.Session.Id,
        Role = "assistant",
        Content = content,
        ReasoningContent = includeReasoning && state.FullReasoningText.Length > 0 ? state.FullReasoningText.ToString() : null,
        ModeId = state.Mode.Id,
        ModelId = state.ModelId,
        ToolCalls = state.ExecutedTools,
        CreatedDiffs = state.CreatedDiffs,
        Todos = state.TodosChanged ? state.Todos : null,
        PromptTokens = state.TotalPromptTokens,
        CompletionTokens = state.TotalCompletionTokens,
        CacheReadTokens = state.TotalCacheReadTokens,
        CacheCreationTokens = state.TotalCacheCreationTokens,
        EstimatedCostUsd = state.EstimatedCostUsd,
        ContextUsedTokens = state.ContextUsedTokens > 0 ? state.ContextUsedTokens : null,
        ContextLimitTokens = state.ContextUsedTokens > 0 ? state.AvailableInputBudget : null,
        DurationSeconds = Math.Max(1, (int)Math.Round(state.TurnStopwatch.Elapsed.TotalSeconds)),
        CreatedAtUtc = DateTime.UtcNow
    };
}
