using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>Executes the tool calls requested by the model in one round of the agent loop.</summary>
public interface IToolLoopRunner
{
    /// <summary>
    /// Runs every call (parallel where safe), emitting <c>tool_start</c>, <c>tool_result</c> and
    /// <c>diff_created</c> events, and updates the turn state including loop-guard and iteration budget.
    /// </summary>
    IAsyncEnumerable<AgentStreamEvent> RunAsync(AgentTurnState state, string turnContent, List<LlmToolCall> toolCalls, int iteration);

    /// <summary>Groups consecutive concurrency-safe calls into one batch; every other call runs alone.</summary>
    List<List<LlmToolCall>> PartitionIntoExecutionBatches(List<LlmToolCall> calls);

    /// <summary>Executes one call behind argument validation and the approved-plan write guard, extracting proposed diffs.</summary>
    Task<(ToolExecutionRecord Record, List<PendingDiffChange> Diffs)> ExecuteToolAsync(
        LlmToolCall call,
        ToolExecutionContext context,
        bool isApprovedPlanExecution,
        string? approvedPlanPath,
        CancellationToken ct = default);
}
