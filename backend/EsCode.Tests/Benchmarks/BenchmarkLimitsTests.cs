using EsCode.Application.Models;
using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Running;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Benchmarks;

/// <summary>Per-task caps and how a run's ending is classified.</summary>
public sealed class BenchmarkLimitsTests
{
    private static BenchmarkLimits Limits(int roundTrips = 3, int toolCalls = 3, int tokens = 1000, int wall = 60) => new()
    {
        MaxModelRoundTrips = roundTrips,
        MaxToolCalls = toolCalls,
        MaxTokens = tokens,
        WallTimeSeconds = wall
    };

    [Fact]
    public void RoundTripCap_RefusesTheCallAfterTheLast_AndCancelsTheRun()
    {
        using var monitor = new RunLimitsMonitor(Limits(roundTrips: 2));
        Assert.True(monitor.TryBeginModelCall());
        Assert.True(monitor.TryBeginModelCall());
        Assert.Null(monitor.CapHit);

        Assert.False(monitor.TryBeginModelCall());
        Assert.Equal(RunLimitsMonitor.ModelRoundTripsCap, monitor.CapHit);
        Assert.Equal(2, monitor.ModelRoundTrips);
        Assert.True(monitor.Token.IsCancellationRequested);
    }

    [Fact]
    public void TokenCap_CountsPromptAndCompletion_AndKeepsCacheCounts()
    {
        using var monitor = new RunLimitsMonitor(Limits(tokens: 1000));
        monitor.RecordModelUsage(600, 300, 100, 50);
        Assert.Null(monitor.CapHit);
        monitor.RecordModelUsage(90, 20, 0, 0);

        Assert.Equal(RunLimitsMonitor.TokensCap, monitor.CapHit);
        Assert.Equal(690, monitor.PromptTokens);
        Assert.Equal(320, monitor.CompletionTokens);
        Assert.Equal(100, monitor.CacheReadTokens);
        Assert.Equal(50, monitor.CacheCreationTokens);
    }

    [Fact]
    public void ToolCallCap_CountsByTool_AndTheFirstCapWins()
    {
        using var monitor = new RunLimitsMonitor(Limits(toolCalls: 2));
        monitor.RecordToolCall("write_file");
        monitor.RecordToolCall("read_file");
        Assert.Null(monitor.CapHit);
        monitor.RecordToolCall("write_file");

        Assert.Equal(RunLimitsMonitor.ToolCallsCap, monitor.CapHit);
        Assert.Equal(2, monitor.ToolCallsByTool["write_file"]);
        Assert.Equal(1, monitor.ToolCallsByTool["read_file"]);

        monitor.Trip(RunLimitsMonitor.TokensCap);
        Assert.Equal(RunLimitsMonitor.ToolCallsCap, monitor.CapHit);
    }

    [Fact]
    public async Task WallTimeCap_CancelsTheRun()
    {
        using var monitor = new RunLimitsMonitor(Limits(wall: 1));
        monitor.StartClock();

        await Task.Delay(TimeSpan.FromSeconds(10), monitor.Token).ContinueWith(_ => { }, TaskScheduler.Default);

        Assert.Equal(RunLimitsMonitor.WallTimeCap, monitor.CapHit);
    }

    [Fact]
    public void ScenarioLimits_OverrideOnlyWhatTheySet()
    {
        var limits = Limits().With(new BenchmarkLimitOverrides { MaxModelRoundTrips = 9 });
        Assert.Equal(9, limits.MaxModelRoundTrips);
        Assert.Equal(3, limits.MaxToolCalls);
        Assert.Same(limits, limits.With(null));
    }

    [Theory]
    [InlineData("tokens", StopReasons.Cancelled, 0, FailureCategories.CapHit)]
    [InlineData("tokens", StopReasons.LoopGuard, 3, FailureCategories.CapHit)]
    [InlineData(null, StopReasons.LoopGuard, 3, FailureCategories.LoopGuard)]
    [InlineData(null, StopReasons.ModelError, 0, FailureCategories.ModelError)]
    [InlineData(null, StopReasons.Completed, 2, FailureCategories.ApprovalNeeded)]
    [InlineData(null, StopReasons.Completed, 0, FailureCategories.VerificationFailed)]
    [InlineData(null, StopReasons.Other, 0, FailureCategories.Other)]
    [InlineData(null, StopReasons.Cancelled, 0, FailureCategories.Other)]
    public void FailureCategory_FollowsCapThenStopReasonThenApprovals(string? capHit, string stopReason, int denied, string expected)
        => Assert.Equal(expected, TaskRunner.Categorize(capHit, stopReason, denied));

    [Fact]
    public void StopReason_IsReadGenericallyFromStreamEvents()
    {
        Assert.Equal(StopReasons.Completed, Summary(Job(AgentTaskStatus.Completed, "done")));
        Assert.Equal(StopReasons.Completed, Summary(Job(AgentTaskStatus.WaitingForApproval, "[Verification Failed] x")));
        Assert.Equal(StopReasons.LoopGuard, Summary(Job(AgentTaskStatus.Paused, "[Loop Stopped] same call three times")));
        Assert.Equal(StopReasons.AgentBudget, Summary(Job(AgentTaskStatus.Paused, "[Budget Reached] ...")));
        Assert.Equal(StopReasons.AgentBudget, Summary(Job(AgentTaskStatus.Paused, "[Turn Limit] ...")));
        Assert.Equal(StopReasons.Other, Summary(Job(AgentTaskStatus.Paused, "[Something New] ...")));
        Assert.Equal(StopReasons.Other, Summary(Job(AgentTaskStatus.Paused, "no marker")));
        Assert.Equal(StopReasons.Cancelled, Summary(Job(AgentTaskStatus.Cancelled, "")));
        Assert.Equal(StopReasons.Other, Summary());
        Assert.Equal(
            StopReasons.ModelError,
            Summary(Job(AgentTaskStatus.Failed, "x"), new AgentStreamEvent("error", Text: "boom", Error: new AgentErrorInfo("Auth", "msg", "detail"))));
    }

    [Fact]
    public void UnknownStreamEvents_DoNotBreakTheRunner_AndUnknownStopsBecomeOther()
    {
        var withLoopEvent = new AgentTurnSummary();
        withLoopEvent.BeginTurn();
        withLoopEvent.Observe(new AgentStreamEvent("loop_guard_stop", Text: "identical call repeated"));
        withLoopEvent.Observe(Job(AgentTaskStatus.Completed, "x"));
        Assert.Equal(StopReasons.LoopGuard, withLoopEvent.StopReason);
        Assert.Contains("loop_guard_stop", withLoopEvent.UnknownEventTypes);

        var withNewStop = new AgentTurnSummary();
        withNewStop.BeginTurn();
        withNewStop.Observe(new AgentStreamEvent("turn_stopped", Text: "some new reason"));
        Assert.Equal(StopReasons.Other, withNewStop.StopReason);

        var harmless = new AgentTurnSummary();
        harmless.BeginTurn();
        harmless.Observe(new AgentStreamEvent("checkpoint_created", Text: "x"));
        harmless.Observe(Job(AgentTaskStatus.Completed, "x"));
        Assert.Equal(StopReasons.Completed, harmless.StopReason);
        Assert.Contains("checkpoint_created", harmless.UnknownEventTypes);
    }

    [Fact]
    public void SubAgentJobs_DoNotDecideTheStopReason_AndFailedToolsAreCounted()
    {
        var summary = new AgentTurnSummary();
        summary.BeginTurn();
        summary.Observe(Job(AgentTaskStatus.Completed, "main"));
        summary.Observe(new AgentStreamEvent("subagent", SubAgent: new AgentJob { ParentJobId = "main", Status = AgentTaskStatus.Failed }));
        summary.Observe(new AgentStreamEvent("tool_result", Tool: new ToolExecutionRecord { ToolName = "run_terminal", Success = false }));
        summary.Observe(new AgentStreamEvent("tool_result", Tool: new ToolExecutionRecord { ToolName = "read_file", Success = true }));

        Assert.Equal(StopReasons.Completed, summary.StopReason);
        Assert.Equal(1, summary.FailedToolCalls);
    }

    private static AgentStreamEvent Job(AgentTaskStatus status, string summary) =>
        new("subagent", SubAgent: new AgentJob { Status = status, ResultSummary = summary });

    private static string Summary(params AgentStreamEvent[] events)
    {
        var summary = new AgentTurnSummary();
        summary.BeginTurn();
        foreach (var evt in events)
        {
            summary.Observe(evt);
        }
        return summary.StopReason;
    }
}
