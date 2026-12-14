using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Application.Services.Agent.Todos;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// The <c>update_todos</c> tool through whole turns against a scripted model (no live model): offered in every
/// mode, streamed as a <c>todos</c> event, stored with the session, fed back to the model on the next turn
/// outside the cached system prompt, kept through compaction, and neutral for the loop guard.
/// </summary>
public sealed class TodoToolTurnTests : IDisposable
{
    private const string Answer = "All steps are done and the result is summarised here for the user.";
    private const string TwoSteps =
        "{\"todos\":[{\"id\":\"1\",\"content\":\"Inspect the parser\",\"status\":\"in_progress\"},{\"id\":\"2\",\"content\":\"Report findings\",\"status\":\"pending\"}]}";
    private const string TwoStepsAdvanced =
        "{\"todos\":[{\"id\":\"1\",\"content\":\"Inspect the parser\",\"status\":\"completed\"},{\"id\":\"2\",\"content\":\"Report findings\",\"status\":\"in_progress\"}]}";

    private AgentTestHost? _host;

    private async Task<AgentTestHost> HostAsync(FuncLlm llm)
    {
        _host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm);
        RegressionFixtures.SeedFiles(_host, 3);
        await RegressionModes.RegisterCustomModesAsync(_host);
        return _host;
    }

    private static bool IsSummaryCall(LlmCompletionRequest r) => r.Tools is null || r.Tools.Count == 0;

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task TodoToolCall_StreamsTodosEvent_AndIsStoredWithTheSession(string modeId)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? llm.Calls((TodoListValidator.ToolName, TwoSteps))
            : FuncLlm.Text(modeId == "plan" ? RegressionFixtures.PlanText : Answer));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, modeId, "Look at the parser in several steps");

        Assert.Null(run.Failure);
        Assert.Contains(llm.Requests[0].Tools!, t => t.Name == TodoListValidator.ToolName);
        // Plan mode also records its internal plan save; only the to-do call is the model's.
        var result = Assert.Single(run.ToolResults, t => t.ToolName == TodoListValidator.ToolName);
        Assert.True(result.Allowed && result.Success);
        Assert.Contains("tool_result:update_todos:ok todos", run.Sequence);

        var todos = Assert.Single(run.Events, e => e.Type == "todos").Todos!;
        Assert.Equal(["1", "2"], todos.Select(t => t.Id).ToArray());
        Assert.Equal([TodoItem.InProgress, TodoItem.Pending], todos.Select(t => t.Status).ToArray());

        // Stored with the session: a fresh read (as after an app restart) returns the same list.
        var reloaded = await host.Get<IChatRepository>().GetSessionAsync(run.SessionId);
        var stored = TodoListText.CurrentList(reloaded!.Messages);
        Assert.NotNull(stored);
        Assert.Equal(["Inspect the parser", "Report findings"], stored!.Select(t => t.Content).ToArray());
        Assert.Null(run.StopReason);
    }

    [Fact]
    public async Task TwoItemsInProgress_AreRejected_AndTheModelIsToldWhy()
    {
        const string twoInProgress =
            "{\"todos\":[{\"id\":\"1\",\"content\":\"A\",\"status\":\"in_progress\"},{\"id\":\"2\",\"content\":\"B\",\"status\":\"in_progress\"}]}";
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0 ? llm.Calls((TodoListValidator.ToolName, twoInProgress)) : FuncLlm.Text(Answer));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, "agent", "Do it in steps");

        Assert.Null(run.Failure);
        var result = Assert.Single(run.ToolResults);
        Assert.True(result.Allowed);
        Assert.False(result.Success);
        Assert.DoesNotContain(run.Events, e => e.Type == "todos");
        var toolMessage = llm.Requests[1].Messages.Last(m => m.Role == "tool");
        Assert.Contains("only one step may be in progress", toolMessage.Content);
        Assert.Null(TodoListText.CurrentList(run.Session!.Messages));
    }

    [Fact]
    public async Task NextTurn_SeesTheList_InItsUserMessage_NotInTheCachedSystemPrompt()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0 ? llm.Calls((TodoListValidator.ToolName, TwoSteps)) : FuncLlm.Text(Answer));
        var host = await HostAsync(llm);
        var first = await host.RunTurnAsync(llm, "agent", "Start the work");
        int before = llm.Requests.Count;

        await host.RunTurnAsync(llm, "agent", "Continue", sessionId: first.SessionId);

        var sent = llm.Requests[before].Messages;
        Assert.DoesNotContain(TodoListText.PromptTag, sent[0].Content);
        Assert.Equal("user", sent[^1].Role);
        Assert.Contains($"<{TodoListText.PromptTag}>", sent[^1].Content);
        Assert.Contains("[~] 1: Inspect the parser", sent[^1].Content);
        Assert.EndsWith("Continue", sent[^1].Content);
    }

    [Fact]
    public async Task TheList_SurvivesCompaction_AsStructuredState()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, r) => IsSummaryCall(r)
            ? FuncLlm.Text("Summary written by the model without any to-do list in it.")
            : i == 0 ? llm.Calls((TodoListValidator.ToolName, TwoSteps)) : FuncLlm.Text(Answer));
        var host = await HostAsync(llm);
        var first = await host.RunTurnAsync(llm, "agent", "Start the work");
        for (int turn = 0; turn < 4; turn++)
        {
            await host.RunTurnAsync(llm, "agent", $"Question {turn}", sessionId: first.SessionId);
        }

        var compaction = await host.Get<IChatCompactor>().CompactSessionAsync(first.SessionId);
        Assert.Equal(ChatCompactionStatus.Compacted, compaction.Status);
        int before = llm.Requests.Count;
        await host.RunTurnAsync(llm, "agent", "Go on", sessionId: first.SessionId);

        var sent = llm.Requests.Skip(before).First(r => !IsSummaryCall(r)).Messages;
        Assert.Contains(sent, m => m.Content.Contains("Summary written by the model", StringComparison.Ordinal));
        Assert.Contains("[~] 1: Inspect the parser", sent[^1].Content);
    }

    [Fact]
    public async Task RepeatedIdenticalLists_BetweenReads_NeverStopTheTurn_AndAreReportedUnchanged()
    {
        // Read-only mode (no file revision changes): the same list sent five times between distinct reads.
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i < 5
            ? llm.Calls(("read_file", $"{{\"path\":\"src/file{i % 3}.txt\",\"startLine\":{i + 1}}}"), (TodoListValidator.ToolName, TwoSteps))
            : FuncLlm.Text(Answer));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, "ask", "Explore");

        Assert.Null(run.Failure);
        Assert.Null(run.StopReason);
        Assert.Single(run.Events, e => e.Type == "todos");
        var todoResults = run.ToolResults.Where(t => t.ToolName == TodoListValidator.ToolName).ToList();
        Assert.Equal(5, todoResults.Count);
        Assert.All(todoResults.Skip(1), t => Assert.Contains("unchanged", t.ResultContent));
    }

    [Fact]
    public async Task RoundsOfOnlyTodoUpdates_AreNotProgress_AndEndInANoProgressStop()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => llm.Calls((TodoListValidator.ToolName, i % 2 == 0 ? TwoSteps : TwoStepsAdvanced)));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, "agent", "Plan forever");

        Assert.Null(run.Failure);
        Assert.Equal(TurnStopReasons.NoProgress, run.StopReason);
        Assert.Equal(TurnLimits.DefaultMaxNoProgressRounds, run.ToolResults.Count);
    }

    public void Dispose() => _host?.Dispose();
}
