using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Llm;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Models without native tool calling answer with <c>&lt;tool_call&gt;</c> blocks in their text (the XML
/// tool protocol fallback). The same loop protection has to hold for them, in Plan mode above all, and the
/// blocks must never reach the user or the saved plan.
/// </summary>
public sealed class TextToolProtocolLoopTests : IDisposable
{
    private const string PlanText = RegressionFixtures.PlanText;

    private readonly FakeLlmHttpHandler _handler = new();
    private readonly RecordingWait _wait = new();
    private AgentTestHost? _host;

    private AgentTestHost Host(ILlmClient llm, int files = 0)
    {
        _host = new AgentTestHost(llmClient: llm);
        RegressionFixtures.SeedFiles(_host, files);
        return _host;
    }

    private static string Block(string name, string argumentsJson) =>
        $"<tool_call>{{\"name\": \"{name}\", \"arguments\": {argumentsJson}}}</tool_call>";

    [Fact]
    public async Task PlanMode_TextProtocolRead_IsExecuted_AndNeverShownOrSaved()
    {
        var llm = new FuncLlm((i, _) => i == 0
            ? FuncLlm.Text("Let me look.\n" + Block("read_file", "{\"path\":\"src/file0.txt\"}"))
            : FuncLlm.Text(PlanText));
        var host = Host(llm, files: 1);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        Assert.Null(run.Failure);
        Assert.Equal(2, run.LlmCalls);
        Assert.True(Assert.Single(run.ToolResults, t => t.ToolName == "read_file").Success);
        Assert.DoesNotContain("<tool_call", run.Text);
        var plan = File.ReadAllText(Assert.Single(RegressionFixtures.PlanFiles(host)));
        Assert.DoesNotContain("<tool_call", plan);
        Assert.Contains("- [ ] Create `src/app.ts`", plan);
        Assert.Null(run.StopReason);
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task SameTextProtocolCallForever_IsStoppedAtTheThirdRepeat(string modeId)
    {
        var llm = new FuncLlm((_, req) => req.Tools is null
            ? FuncLlm.Text(PlanText)
            : FuncLlm.Text(Block("read_file", "{\"path\":\"src/file0.txt\"}")));
        var host = Host(llm, files: 1);
        await RegressionModes.RegisterCustomModesAsync(host);

        var run = await host.RunTurnAsync(llm, modeId, "Plan the feature");

        Assert.Null(run.Failure);
        Assert.Equal(3, run.ToolResults.Count(t => t.ToolName == "read_file"));
        Assert.Equal("repeated_tool_call", run.StopReason);
        Assert.Single(run.TerminalEvents);
        Assert.DoesNotContain("<tool_call", run.Text);
        // Read-only modes still get their answer from one closing call; write-capable ones stop as before.
        Assert.Equal(RegressionModes.CanWrite(modeId) ? 3 : 4, run.LlmCalls);
        Assert.Equal(modeId == "plan" ? 1 : 0, RegressionFixtures.PlanFiles(host).Length);
    }

    [Fact]
    public async Task PlanMode_TextProtocolWriteAttempts_AreDenied_Stopped_AndThePlanIsStillSaved()
    {
        var llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text(PlanText)
            : FuncLlm.Text(Block("write_file", $"{{\"path\":\"plans/plan.md\",\"content\":\"draft {i}\"}}")));
        var host = Host(llm);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        Assert.Null(run.Failure);
        Assert.Equal(4, run.ToolResults.Count(t => t.ToolName == "write_file"));
        Assert.All(run.ToolResults.Where(t => t.ToolName == "write_file"), t => Assert.Contains("PLAN MODE", t.ResultContent));
        Assert.Equal("tool_failures", run.StopReason);
        Assert.Equal(5, run.LlmCalls);
        var plan = Assert.Single(RegressionFixtures.PlanFiles(host));
        Assert.NotEqual("plan.md", Path.GetFileName(plan));
    }

    [Fact]
    public async Task PlanMode_ClosingAnswerThatIsOnlyAToolCall_SavesNoPlan_AndStillEnds()
    {
        // A model that cannot stop calling tools even when it is told they are gone.
        var llm = new FuncLlm((i, _) => FuncLlm.Text(Block("read_file", "{\"path\":\"src/file0.txt\"}")));
        var host = Host(llm, files: 1);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        Assert.Null(run.Failure);
        Assert.Equal(4, run.LlmCalls);
        Assert.Single(run.TerminalEvents);
        Assert.Equal("repeated_tool_call", run.StopReason);
        Assert.DoesNotContain("<tool_call", run.Text);
        Assert.Empty(RegressionFixtures.PlanFiles(host));
        Assert.Equal(AgentTaskStatus.Paused, run.JobStatus);
    }

    [Fact]
    public async Task MalformedToolCallBlock_IsNotExecuted_AndTheEmptyAnswerIsExplained()
    {
        var llm = new FuncLlm((_, _) => FuncLlm.Text("<tool_call>{\"name\": \"read_file\", \"arguments\": {\"path\": </tool_call>"));
        var host = Host(llm);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        Assert.Null(run.Failure);
        Assert.Equal(1, run.LlmCalls);
        Assert.Empty(run.ToolResults);
        Assert.Equal("empty_response", run.StopReason);
        Assert.DoesNotContain("<tool_call", run.Text);
    }

    /// <summary>
    /// The whole fallback path through the real OpenAI-compatible client over a fake HTTP endpoint that
    /// rejects native tools: every tool round is a 400 followed by the text-protocol request.
    /// </summary>
    [Fact]
    public async Task RealClientFallback_PlanModeLoop_IsStopped_AndThePlanComesFromTheClosingCall()
    {
        const string unsupported = "{\"error\":{\"message\":\"registry.ollama.ai/library/gemma:2b does not support tools\"}}";
        for (int round = 0; round < 3; round++)
        {
            _handler
                .EnqueueStatus(400, unsupported)
                .EnqueueOpenAiText(Block("read_file", "{\"path\":\"src/file0.txt\"}"));
        }
        _handler.EnqueueOpenAiText(PlanText);
        var client = new OpenAiCompatibleLlmClient(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync));
        var host = Host(client, files: 1);

        var run = await host.RunTurnAsync(client, "plan", "Plan the feature");

        Assert.Null(run.Failure);
        Assert.Equal(7, _handler.RequestCount);
        Assert.Equal(LlmTurnStreamer.TextToolProtocolNotice, Assert.Single(run.Events, e => e.Type == "notice").Text);
        Assert.Equal(3, run.ToolResults.Count(t => t.ToolName == "read_file"));
        Assert.Equal("repeated_tool_call", run.StopReason);
        Assert.Contains("## Tool Calling Format", _handler.RequestBodies[1]);
        Assert.DoesNotContain("\"tools\"", _handler.RequestBodies[6]); // the closing call offers no tools
        Assert.DoesNotContain("<tool_call", run.Text);
        Assert.Single(RegressionFixtures.PlanFiles(host));
        Assert.Single(run.TerminalEvents);
    }

    public void Dispose()
    {
        _host?.Dispose();
        _handler.Dispose();
    }
}
