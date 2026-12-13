using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>Assembles the workspace context block and the system prompt for a chat turn.</summary>
public interface IContextAssembler
{
    /// <summary>
    /// Builds the enriched context for the turn, stores it (and the build time) on <paramref name="state"/>
    /// and returns the context references that were resolved.
    /// </summary>
    Task<List<string>> BuildWorkspaceContextAsync(AgentTurnState state, CancellationToken ct = default);

    /// <summary>Mode instructions + workspace header + enabled rules + skills invoked by slash command.</summary>
    Task<string> BuildSystemPromptAsync(ModeProfile mode, string workspace, string userPrompt, CancellationToken ct = default);

    /// <summary>Plan-mode discovery block: workspace inventory and a few reference files.</summary>
    Task<string> BuildPlanningDiscoveryContextAsync(string workspace, string userPrompt, int maxTokens, CancellationToken ct = default);
}
