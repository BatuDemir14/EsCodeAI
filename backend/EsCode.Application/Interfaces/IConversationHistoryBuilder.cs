using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>Builds and budget-trims the message list sent to the model.</summary>
public interface IConversationHistoryBuilder
{
    /// <summary>
    /// Returns system prompt + selected prior messages + the final user prompt. The last message of
    /// <paramref name="session"/> is treated as the current user message and is always kept.
    /// </summary>
    Task<List<LlmChatMessage>> BuildAsync(
        ChatSession session,
        string workspace,
        string systemPrompt,
        string enrichedContext,
        string multitaskSynthesisContext,
        int availableInputBudget,
        bool isApprovedPlanExecution,
        CancellationToken ct = default);

    /// <summary>Shrinks tool outputs and drops old messages in place until the list fits the input budget.</summary>
    void EnforceHardInputBudget(List<LlmChatMessage> messages, int protectedPrefixCount, int availableInputBudget);

    int EstimateMessagesTokens(IEnumerable<LlmChatMessage> messages);
}
