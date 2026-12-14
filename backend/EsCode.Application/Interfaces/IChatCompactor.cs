using EsCode.Application.Models;
using EsCode.Application.Services.Agent.Compaction;
using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Replaces the oldest messages of a chat session by a model-written summary in what is sent to the model.
/// The messages themselves stay stored (marked as compacted) so the user still sees the whole conversation.
/// </summary>
public interface IChatCompactor
{
    /// <summary>
    /// Decides whether the turn that is about to run should summarise first. The last message of
    /// <paramref name="session"/> is the current user message and is never part of the plan.
    /// Returns null when the request is under the threshold or a summary would not help.
    /// </summary>
    /// <param name="fixedTokens">Tokens of the system prompt, workspace context and current user message.</param>
    ChatCompactionPlan? PlanForTurn(ChatSession session, int fixedTokens, int availableInputBudget, AppSettings settings);

    /// <summary>
    /// Runs the summary call and stores the result. Never throws for a failed or timed-out call: it returns
    /// <see cref="ChatCompactionStatus.Failed"/> and leaves the session untouched. Throws only when
    /// <paramref name="ct"/> is cancelled.
    /// </summary>
    Task<ChatCompactionResult> CompactAsync(
        ChatCompactionPlan plan,
        string? sessionProviderId,
        string? sessionModelId,
        AppSettings settings,
        CancellationToken ct = default);

    /// <summary>Manual compaction of a stored session, regardless of how full its context is.</summary>
    Task<ChatCompactionResult> CompactSessionAsync(string sessionId, CancellationToken ct = default);
}
