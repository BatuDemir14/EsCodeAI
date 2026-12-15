using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent.Compaction;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// Runs before the conversation of a turn is built: when the context is nearly full, the oldest messages are
/// summarised first. If that fails the turn goes on and the history builder trims as it always did.
/// </summary>
public sealed class TurnCompactionStep
{
    private readonly IChatCompactor _compactor;
    private readonly IContextEngine _contextEngine;

    public TurnCompactionStep(IChatCompactor compactor, IContextEngine contextEngine)
    {
        _compactor = compactor;
        _contextEngine = contextEngine;
    }

    /// <summary>
    /// Emits <c>compaction_start</c> and then <c>compaction</c> (summary stored) or <c>compaction_failed</c>
    /// (turn continues with trimming). Emits nothing when no summary is needed. A cancelled turn sets
    /// <see cref="AgentTurnState.WasCancelled"/> instead of throwing.
    /// </summary>
    public async IAsyncEnumerable<AgentStreamEvent> RunAsync(AgentTurnState state, string multitaskSynthesisContext)
    {
        int fixedTokens = HistoryBudget.FixedTokens(
            _contextEngine, state.SystemPrompt, state.EnrichedContext, multitaskSynthesisContext, state.UserPromptText);
        var plan = _compactor.PlanForTurn(state.Session, fixedTokens, state.AvailableInputBudget, state.Settings);
        if (plan is null)
        {
            yield break;
        }

        yield return new AgentStreamEvent("compaction_start");

        ChatCompactionResult? result = null;
        try
        {
            result = await _compactor.CompactAsync(plan, state.Provider.Id, state.ModelId, state.Settings, state.LinkedCt);
        }
        catch (OperationCanceledException)
        {
            state.WasCancelled = true;
        }

        if (result is null)
        {
            yield break;
        }

        yield return result.IsCompacted
            ? new AgentStreamEvent("compaction", Compaction: result)
            : new AgentStreamEvent("compaction_failed", Text: result.Message ?? ChatCompactor.FailedMessage);
    }
}
