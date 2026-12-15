using EsCode.Application.Models;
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

    /// <summary>Mode instructions + workspace header + enabled rules + project rule files + skills invoked by slash command.</summary>
    Task<string> BuildSystemPromptAsync(ModeProfile mode, string workspace, string userPrompt, CancellationToken ct = default);

    /// <summary>
    /// The same prompt split into the part that never changes within a session (cacheable prefix, including
    /// the project rule files) and the part that depends on the current user prompt.
    /// </summary>
    Task<SystemPromptParts> BuildSystemPromptPartsAsync(ModeProfile mode, string workspace, string userPrompt, CancellationToken ct = default);

    /// <summary>
    /// As above for an open workspace: the header names its first root, and the project rule files of every
    /// root are loaded (labelled by root when there are several).
    /// </summary>
    Task<SystemPromptParts> BuildSystemPromptPartsAsync(ModeProfile mode, Workspace openWorkspace, string userPrompt, CancellationToken ct = default);

    /// <summary>Plan-mode discovery block: workspace inventory and a few reference files.</summary>
    Task<string> BuildPlanningDiscoveryContextAsync(string workspace, string userPrompt, int maxTokens, CancellationToken ct = default);
}
