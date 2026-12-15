using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Every mode (Ask, Plan, Agent, Debug and two custom modes) through the core scenarios of a turn, end to end
/// against a scripted model. Each scenario pins how the turn ends: events, stored messages and job status.
/// </summary>
public sealed class ModeScenarioMatrixTests : IDisposable
{
    private const string FinalAnswer = "The parser lives in src/file0.txt and needs no further change today.";

    private AgentTestHost? _host;

    private async Task<AgentTestHost> HostAsync(FuncLlm llm)
    {
        _host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm);
        RegressionFixtures.SeedFiles(_host, 3);
        await RegressionModes.RegisterCustomModesAsync(_host);
        return _host;
    }

    private static void AssertCompleted(TurnRun run, int llmCalls)
    {
        Assert.Null(run.Failure);
        Assert.Equal(llmCalls, run.LlmCalls);
        Assert.Equal("session", run.Events[0].Type);
        Assert.Equal("done", run.Events[^1].Type);
        Assert.Equal("usage", run.Events[^2].Type);
        Assert.Single(run.TerminalEvents);
        Assert.Null(run.StopReason);
        Assert.Equal("user,assistant", run.Roles);
        Assert.Equal(AgentTaskStatus.Completed, run.JobStatus);
        Assert.Contains(FinalAnswer, run.LastAssistantContent);
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task PlainAnswer(string modeId)
    {
        var llm = new FuncLlm((_, _) => FuncLlm.Text(FinalAnswer));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, modeId, "Where is the parser?");

        AssertCompleted(run, llmCalls: 1);
        Assert.Empty(run.ToolResults);
        Assert.Equal(FinalAnswer, run.Text);
        Assert.Equal("session subagent:Running delta subagent:Completed usage done", run.Sequence);
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task OneTool(string modeId)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? llm.Calls(("read_file", "{\"path\":\"src/file0.txt\"}"))
            : FuncLlm.Text(FinalAnswer));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, modeId, "Where is the parser?");

        AssertCompleted(run, llmCalls: 2);
        var read = Assert.Single(run.ToolResults);
        Assert.True(read.Success);
        Assert.Contains("content 0", read.ResultContent);
        Assert.Equal(
            "session subagent:Running tool_start:read_file tool_result:read_file:ok delta subagent:Completed usage done",
            run.Sequence);
        // The second request carries the tool result back to the model.
        Assert.Contains(llm.Requests[1].Messages, m => m.Role == "tool" && m.Content.Contains("content 0"));
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task MultiStepTools(string modeId)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i switch
        {
            0 => llm.Calls(("list_directory", "{\"path\":\"src\"}"), ("read_file", "{\"path\":\"src/file0.txt\"}")),
            1 => llm.Calls(("search_code", "{\"query\":\"content\"}")),
            2 => llm.Calls(("read_file", "{\"path\":\"src/file1.txt\"}"), ("read_file", "{\"path\":\"src/file2.txt\"}")),
            _ => FuncLlm.Text(FinalAnswer)
        });
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, modeId, "Where is the parser?");

        AssertCompleted(run, llmCalls: 4);
        Assert.Equal(
            ["list_directory", "read_file", "search_code", "read_file", "read_file"],
            run.ToolResults.Select(t => t.ToolName));
        Assert.All(run.ToolResults, t => Assert.True(t.Success, t.ResultContent));
        Assert.Equal(5, run.Session!.Messages[^1].ToolCalls.Count);
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task UnknownTool_IsDenied_AndTheTurnGoesOn(string modeId)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? llm.Calls(("delete_everything", "{\"path\":\".\"}"))
            : FuncLlm.Text(FinalAnswer));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, modeId, "Where is the parser?");

        AssertCompleted(run, llmCalls: 2);
        var denied = Assert.Single(run.ToolResults);
        Assert.False(denied.Allowed);
        Assert.Contains("Unknown tool", denied.ResultContent);
        Assert.True(File.Exists(Path.Combine(host.Workspace, "src", "file0.txt")));
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task WriteTool_IsAppliedOnlyWhereTheModeAllowsIt(string modeId)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? llm.Calls(("write_file", "{\"path\":\"notes/out.txt\",\"content\":\"written by the agent\"}"))
            : FuncLlm.Text(FinalAnswer));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, modeId, "Write the note");

        AssertCompleted(run, llmCalls: 2);
        var write = Assert.Single(run.ToolResults, t => t.ToolName == "write_file");
        var target = Path.Combine(host.Workspace, "notes", "out.txt");
        if (RegressionModes.CanWrite(modeId))
        {
            Assert.True(write.Success, write.ResultContent);
            Assert.Equal("written by the agent", File.ReadAllText(target));
            Assert.Single(run.Events, e => e.Type == "diff_created");
            Assert.Contains(run.ToolResults, t => t.ToolName == "verify_changes" && t.Success);
        }
        else
        {
            Assert.False(write.Allowed);
            Assert.Contains("Permission Denied", write.ResultContent);
            Assert.False(File.Exists(target));
            Assert.DoesNotContain(run.Events, e => e.Type == "diff_created");
            Assert.Equal(modeId == "plan", write.ResultContent.Contains("PLAN MODE", StringComparison.Ordinal));
        }
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task ToolError_IsReportedToTheModel_AndTheTurnGoesOn(string modeId)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? llm.Calls(("read_file", "{\"path\":\"src/does-not-exist.txt\"}"))
            : FuncLlm.Text(FinalAnswer));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, modeId, "Where is the parser?");

        AssertCompleted(run, llmCalls: 2);
        var failed = Assert.Single(run.ToolResults);
        Assert.False(failed.Success);
        Assert.Contains(llm.Requests[1].Messages, m => m.Role == "tool" && m.Content == failed.ResultContent);
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task CancellationMidStream_EndsTheTurnAsCancelled_WithoutATerminalEvent(string modeId)
    {
        using var cts = new CancellationTokenSource();
        var llm = new FuncLlm((_, _) =>
        [
            new LlmStreamChunk(ContentDelta: "Looking at the parser "),
            new LlmStreamChunk(ContentDelta: "never arrives")
        ]);
        llm.AfterChunk = (_, chunk) =>
        {
            if (chunk == 0) cts.Cancel();
        };
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, modeId, "Where is the parser?", ct: cts.Token);

        Assert.Null(run.Failure);
        Assert.Equal(1, run.LlmCalls);
        Assert.Empty(run.TerminalEvents);
        Assert.Equal("session subagent:Running delta subagent:Cancelled", run.Sequence);
        // The checkpoint is taken before the model is called, so a turn stopped mid-stream still has one to return to.
        Assert.Single(run.Events, e => e.Type == "checkpoint");
        Assert.Equal(AgentTaskStatus.Cancelled, run.JobStatus);
        Assert.Equal("user,assistant", run.Roles);
        Assert.Contains("kullanıcı tarafından durduruldu", run.LastAssistantContent);
        Assert.Empty(RegressionFixtures.PlanFiles(host));
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task ModelError_EndsTheTurnWithOneErrorEvent(string modeId)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? llm.Calls(("read_file", "{\"path\":\"src/file0.txt\"}"))
            : throw new HttpRequestException("LLM API Error (503): overloaded"));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, modeId, "Where is the parser?");

        Assert.Null(run.Failure);
        Assert.Equal(2, run.LlmCalls);
        var error = Assert.Single(run.TerminalEvents);
        Assert.Equal("error", error.Type);
        Assert.NotNull(error.Error);
        Assert.Equal("error", run.Events[^1].Type);
        Assert.Equal(AgentTaskStatus.Failed, run.JobStatus);
        // The tool work done before the error is kept.
        Assert.Equal("user,assistant", run.Roles);
        Assert.Single(run.Session!.Messages[^1].ToolCalls);
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task ModelRetry_IsShownAndTheTurnCompletes(string modeId)
    {
        var llm = new FuncLlm((_, _) =>
        [
            new LlmStreamChunk(Retry: new LlmRetryNotice(1, 3, 2, LlmErrorKind.RateLimit)),
            new LlmStreamChunk(Retry: new LlmRetryNotice(2, 3, 4, LlmErrorKind.RateLimit)),
            new LlmStreamChunk(ContentDelta: FinalAnswer, PromptTokens: 50, CompletionTokens: 15)
        ]);
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, modeId, "Where is the parser?");

        AssertCompleted(run, llmCalls: 1);
        Assert.Equal([1, 2], run.Events.Where(e => e.Type == "retrying").Select(e => e.Retry!.Attempt));
        Assert.Equal("session subagent:Running retrying retrying delta subagent:Completed usage done", run.Sequence);
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task MutatingCommand_WaitsForApprovalOnlyWhereTheModeMayRunIt(string modeId)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? llm.Calls(("run_terminal", "{\"command\":\"npm install left-pad\"}"))
            : FuncLlm.Text(FinalAnswer));
        var host = await HostAsync(llm);
        var approvals = host.Get<ITerminalApprovalService>();
        var requested = new List<PendingTerminalApprovalDto>();
        bool turnEndedBeforeDecision = false;
        string? lastEventAtRequest = null;
        var seen = new List<AgentStreamEvent>();
        string sessionId = "approval-" + modeId;
        using var listener = approvals.RegisterSessionListener(sessionId, approval =>
        {
            // The turn is parked here until the user decides; the user declines.
            requested.Add(approval);
            turnEndedBeforeDecision = seen.Any(e => e.Type is "done" or "error");
            lastEventAtRequest = seen[^1].Type;
            Assert.True(approvals.ResolveApproval(approval.ApprovalId, TerminalApprovalDecision.Reject));
        });

        var run = await host.RunTurnAsync(llm, modeId, "Install left-pad", sessionId: sessionId, onEvent: seen.Add);

        AssertCompleted(run, llmCalls: 2);
        var terminal = Assert.Single(run.ToolResults);
        Assert.False(terminal.Allowed);
        Assert.False(turnEndedBeforeDecision);
        if (RegressionModes.CanWrite(modeId))
        {
            Assert.Equal("npm install left-pad", Assert.Single(requested).Command);
            Assert.Contains("User declined", terminal.ResultContent);
            Assert.Equal("tool_start", lastEventAtRequest); // the last thing the client saw before being asked
        }
        else
        {
            Assert.Empty(requested); // refused by the mode before anyone is asked
        }
        Assert.False(Directory.Exists(Path.Combine(host.Workspace, "node_modules")));
    }

    [Theory]
    [MemberData(nameof(RegressionModes.WriteCapableData), MemberType = typeof(RegressionModes))]
    public async Task CancellationWhileAnApprovalIsPending_EndsTheTurnAsCancelled(string modeId)
    {
        using var cts = new CancellationTokenSource();
        FuncLlm llm = null!;
        llm = new FuncLlm((_, _) => llm.Calls(("run_terminal", "{\"command\":\"npm install left-pad\"}")));
        var host = await HostAsync(llm);
        string sessionId = "approval-cancel-" + modeId;
        int requests = 0;
        using var listener = host.Get<ITerminalApprovalService>().RegisterSessionListener(sessionId, _ =>
        {
            requests++;
            cts.Cancel(); // the user presses Stop instead of deciding
        });

        var run = await host.RunTurnAsync(llm, modeId, "Install left-pad", sessionId: sessionId, ct: cts.Token);

        Assert.Null(run.Failure);
        Assert.Equal(1, requests);
        Assert.Empty(run.TerminalEvents);
        Assert.Equal(AgentTaskStatus.Cancelled, run.JobStatus);
        Assert.Equal("subagent:Cancelled", run.Sequence.Split(' ')[^1]);
    }

    public void Dispose() => _host?.Dispose();
}
