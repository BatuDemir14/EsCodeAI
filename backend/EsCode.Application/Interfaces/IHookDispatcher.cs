using EsCode.Application.Models;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

/// <summary>Runs the hooks of one event and interprets their exit codes.</summary>
public interface IHookDispatcher
{
    Task<HookDispatchResult> RunAsync(HookInvocation invocation, CancellationToken ct = default);

    /// <summary>Last run of each hook in this process, by <see cref="HookDefinition.Key"/>.</summary>
    IReadOnlyDictionary<string, HookRunInfo> LastRuns { get; }
}
