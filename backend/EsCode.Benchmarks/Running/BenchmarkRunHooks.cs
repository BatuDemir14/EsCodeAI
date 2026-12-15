using EsCode.Application.Models;

namespace EsCode.Benchmarks.Running;

/// <summary>Observation points of a run. They exist for tests (isolation and leak checks); the CLI sets none.</summary>
public sealed class BenchmarkRunHooks
{
    /// <summary>Every stream event of the agent, while the agent runs.</summary>
    public Action<TaskRunContext, AgentStreamEvent>? OnAgentEvent { get; init; }

    /// <summary>After the agent's last turn, before the hidden verification files are copied in.</summary>
    public Action<TaskRunContext>? OnAgentFinished { get; init; }

    /// <summary>After verification, before the task's temp directories are deleted.</summary>
    public Action<TaskRunContext>? BeforeCleanup { get; init; }
}
