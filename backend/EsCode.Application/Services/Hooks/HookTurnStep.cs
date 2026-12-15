using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;

namespace EsCode.Application.Services.Hooks;

/// <summary>
/// The turn-level hook events: <c>UserPromptSubmit</c> when the turn starts and <c>Stop</c> when the model has
/// finished. With no hooks configured nothing is emitted and the turn is unchanged.
/// </summary>
public sealed class HookTurnStep
{
    /// <summary>A Stop hook may send the turn back to the model at most this many times (issue #16).</summary>
    public const int MaxStopContinuations = 3;

    private readonly IHookDispatcher _dispatcher;
    private readonly IHookCatalogService _catalog;
    private readonly HookOptions _options;

    public HookTurnStep(IHookDispatcher dispatcher, IHookCatalogService catalog, HookOptions options)
    {
        _dispatcher = dispatcher;
        _catalog = catalog;
        _options = options;
    }

    /// <summary>
    /// Notices about project hooks that will not run, then the UserPromptSubmit hooks. A block sets
    /// <see cref="AgentTurnState.PromptBlockedByHook"/>; the caller ends the turn before the model is called.
    /// </summary>
    public async IAsyncEnumerable<AgentStreamEvent> BeginTurnAsync(AgentTurnState state)
    {
        if (!_options.Enabled) yield break;

        var roots = state.OpenWorkspace.Roots.Count > 0
            ? state.OpenWorkspace.Roots.Select(r => r.Path).ToList()
            : string.IsNullOrWhiteSpace(state.Workspace) ? [] : [state.Workspace];
        var catalog = _catalog.Load(roots);
        var workspaceFiles = catalog.Files.Where(f => f.Source == HookSources.Workspace && f.Hooks.Count > 0).ToList();
        int unapproved = workspaceFiles.Count(f => !f.Approved);
        if (unapproved > 0)
        {
            yield return new AgentStreamEvent("notice", Text: HookText.UnapprovedNotice(unapproved));
        }
        if (state.IsReadOnlyMode && workspaceFiles.Any(f => f.Approved))
        {
            yield return new AgentStreamEvent("notice", Text: HookText.ReadOnlyNotice);
        }

        var result = await _dispatcher.RunAsync(Invocation(state, HookEvents.UserPromptSubmit) with
        {
            Prompt = state.Request.UserPrompt,
            ExpandedPrompt = state.SlashCommand is null ? null : state.UserPromptText
        }, state.LinkedCt);
        state.TotalToolMs += result.Runs.Sum(r => r.DurationMs);
        foreach (var run in result.Runs)
        {
            yield return new AgentStreamEvent("hook", Hook: run);
        }
        if (result.Blocked)
        {
            state.PromptBlockedByHook = HookText.PromptBlocked(result.Reason);
        }
    }

    /// <summary>
    /// Runs the Stop hooks for the answer the model just finished. When one exits with 2 and
    /// <paramref name="allowContinuation"/> is true, its stderr goes back to the model as untrusted feedback and
    /// <see cref="AgentTurnState.StopHookContinueRequested"/> is set, at most <see cref="MaxStopContinuations"/> times.
    /// </summary>
    public async IAsyncEnumerable<AgentStreamEvent> RunStopAsync(AgentTurnState state, string assistantText, bool allowContinuation)
    {
        state.StopHookContinueRequested = false;
        if (!_options.Enabled || state.StopHooksRan) yield break;

        var result = await _dispatcher.RunAsync(Invocation(state, HookEvents.Stop), state.LinkedCt);
        state.TotalToolMs += result.Runs.Sum(r => r.DurationMs); // hook time counts against the turn
        foreach (var run in result.Runs)
        {
            yield return new AgentStreamEvent("hook", Hook: run);
        }

        if (result.Blocked && allowContinuation && state.StopHookContinuations < MaxStopContinuations)
        {
            state.StopHookContinuations++;
            state.StopHookContinueRequested = true;
            state.LlmMessages.Add(new LlmChatMessage("assistant", assistantText));
            state.LlmMessages.Add(new LlmChatMessage("user", HookText.StopFeedback(result.Reason)));
            yield break;
        }

        state.StopHooksRan = true;
        if (result.Blocked && allowContinuation)
        {
            yield return state.AppendDelta(HookText.StopLimitReached(MaxStopContinuations));
        }
    }

    private static HookInvocation Invocation(AgentTurnState state, string hookEvent) => new(
        hookEvent,
        state.OpenWorkspace.Roots.Count > 0 ? state.OpenWorkspace : Domain.Entities.Workspace.SingleRoot(state.Workspace),
        state.Settings,
        state.Session.Id,
        state.IsReadOnlyMode);
}
