using EsCode.Application.Interfaces;

namespace EsCode.Application.Services.Agent.Compaction;

/// <summary>How the input budget left after the fixed parts of a request is split between history and session files.</summary>
public readonly record struct HistoryBudget(int SessionFiles, int ChatHistory)
{
    /// <summary>Tokens a single prior message may take in the request; longer ones are truncated.</summary>
    public const int MaxPriorMessageTokens = 1800;

    public static HistoryBudget Split(int availableInputBudget, int fixedTokens)
    {
        int remaining = Math.Max(1200, availableInputBudget - fixedTokens);
        int sessionFiles = Math.Min(4000, remaining / 2);
        return new HistoryBudget(sessionFiles, Math.Max(800, remaining - sessionFiles));
    }

    /// <summary>Tokens of the parts every request carries: system prompt, workspace context and the current user message.</summary>
    public static int FixedTokens(
        IContextEngine contextEngine,
        string systemPrompt,
        string enrichedContext,
        string multitaskSynthesisContext,
        string latestUserMessage) =>
        contextEngine.EstimateTokens(systemPrompt)
        + contextEngine.EstimateTokens(enrichedContext)
        + contextEngine.EstimateTokens(multitaskSynthesisContext)
        + contextEngine.EstimateTokens(latestUserMessage) + 64;
}
