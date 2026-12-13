using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Tests.Agent;

public sealed class ToolLoopRunnerTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private IToolLoopRunner Runner => _host.Get<IToolLoopRunner>();

    [Fact]
    public void Partition_GroupsConsecutiveReadOnlyCalls_AndIsolatesWrites()
    {
        var calls = new List<LlmToolCall>
        {
            new("1", "read_file", "{}"), new("2", "list_directory", "{}"),
            new("3", "write_file", "{}"),
            new("4", "read_file", "{}"),
            new("5", "write_file", "{}"), new("6", "write_file", "{}")
        };

        var batches = Runner.PartitionIntoExecutionBatches(calls);

        Assert.Equal(new[] { "1,2", "3", "4", "5", "6" }, batches.Select(b => string.Join(",", b.Select(c => c.Id))).ToArray());
    }

    [Fact]
    public async Task Run_EmitsStartResultAndDiffEvents_AndFeedsResultsBackToTheModel()
    {
        _host.WriteFile("notes.txt", "first note");
        var state = await _host.CreateStateAsync();
        int messagesBefore = state.LlmMessages.Count;
        var calls = new List<LlmToolCall>
        {
            new("c1", "list_directory", "{\"path\":\".\"}"),
            new("c2", "read_file", "{\"path\":\"notes.txt\"}"),
            new("c3", "write_file", "{\"path\":\"out.json\",\"content\":\"{\\\"ok\\\": true}\"}")
        };

        var events = await AgentTestHost.CollectAsync(Runner.RunAsync(state, "working", calls, iteration: 0));

        Assert.Equal(
            "tool_start:list_directory tool_start:read_file tool_result:list_directory tool_result:read_file " +
            "tool_start:write_file tool_result:write_file diff_created",
            AgentTestHost.Types(events));
        Assert.Equal(3, state.ExecutedTools.Count);
        Assert.Equal("out.json", Assert.Single(state.CreatedDiffs).RelativePath);
        Assert.True(state.PendingUnverifiedDiffs);
        Assert.True(state.UserMessagePersisted);
        Assert.False(state.StoppedByLoopGuard);

        // assistant message with the calls + one tool message per call, in call order
        var added = state.LlmMessages.Skip(messagesBefore).ToList();
        Assert.Equal(new[] { "assistant", "tool", "tool", "tool" }, added.Select(m => m.Role).ToArray());
        Assert.Equal(new[] { "c1", "c2", "c3" }, added.Skip(1).Select(m => m.ToolCallId).ToArray());
        Assert.Contains("first note", added[2].Content);
        Assert.DoesNotContain("__diff", added[3].Content);
        Assert.Contains("out.json", state.MainJob.ModifiedFiles);
    }

    [Fact]
    public async Task PlanGuard_BlocksWritesIntoPlansFolder_OnlyDuringApprovedPlanExecution()
    {
        var state = await _host.CreateStateAsync();
        var context = new ToolExecutionContext(state.Workspace, state.Mode, state.Settings, state.Session.Id);
        var planWrite = new LlmToolCall("p1", "write_file", "{\"path\":\"./plans/again.md\",\"content\":\"# dup\"}");
        var planBatch = new LlmToolCall("p2", "batch_write_files", "{\"files\":[{\"path\":\"plans/a.md\",\"content\":\"a\"}]}");

        var (blocked, blockedDiffs) = await Runner.ExecuteToolAsync(planWrite, context, true, "plans/plan-x.md");
        var (blockedBatch, _) = await Runner.ExecuteToolAsync(planBatch, context, true, "plans/plan-x.md");
        var (allowed, allowedDiffs) = await Runner.ExecuteToolAsync(planWrite, context, false, null);

        Assert.False(blocked.Allowed);
        Assert.StartsWith("Plan Guard Blocked", blocked.ResultContent);
        Assert.Contains("plans/plan-x.md", blocked.ResultContent);
        Assert.Empty(blockedDiffs);
        Assert.False(blockedBatch.Allowed);
        Assert.StartsWith("Plan Guard Blocked", blockedBatch.ResultContent);
        Assert.True(allowed.Success);
        Assert.Single(allowedDiffs);
    }

    [Fact]
    public async Task InvalidArgumentJson_IsRejectedBeforeReachingTheBroker()
    {
        var state = await _host.CreateStateAsync();
        var context = new ToolExecutionContext(state.Workspace, state.Mode, state.Settings, state.Session.Id);

        var (record, diffs) = await Runner.ExecuteToolAsync(
            new LlmToolCall("b1", "write_file", "{\"path\": \"a.txt\", \"content\": "), context, false, null);

        Assert.False(record.Allowed);
        Assert.False(record.Success);
        Assert.StartsWith("Invalid tool arguments for 'write_file'", record.ResultContent);
        Assert.Empty(diffs);
        Assert.False(File.Exists(Path.Combine(_host.Workspace, "a.txt")));
    }

    [Fact]
    public async Task RepeatingTheSameCall_TripsTheLoopGuard_AndStopsWithABanner()
    {
        _host.WriteFile("notes.txt", "first note");
        var state = await _host.CreateStateAsync();
        var lastEvents = new List<AgentStreamEvent>();

        for (int i = 0; i < 6 && !state.StoppedByLoopGuard; i++)
        {
            lastEvents = await AgentTestHost.CollectAsync(Runner.RunAsync(
                state, string.Empty, new List<LlmToolCall> { new($"r{i}", "read_file", "{\"path\":\"notes.txt\"}") }, i));
        }

        Assert.True(state.StoppedByLoopGuard);
        Assert.Equal("delta", lastEvents[^1].Type);
        Assert.Contains("🛑", lastEvents[^1].Text);
        Assert.EndsWith(lastEvents[^1].Text!, state.FullAssistantText.ToString());
    }

    [Fact]
    public async Task LastAllowedIteration_ExtendsTheBudget_WhileThereIsForwardProgress()
    {
        var state = await _host.CreateStateAsync();
        int before = state.MaxIterations;

        await AgentTestHost.CollectAsync(Runner.RunAsync(
            state, string.Empty,
            new List<LlmToolCall> { new("w1", "write_file", "{\"path\":\"a.json\",\"content\":\"{}\"}") },
            iteration: before - 1));

        Assert.Equal(before + 25, state.MaxIterations);
        Assert.False(state.BudgetExhausted);
    }

    public void Dispose() => _host.Dispose();
}
