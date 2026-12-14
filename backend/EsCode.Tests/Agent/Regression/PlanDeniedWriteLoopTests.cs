using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Issue #38, cause 2: a Plan-mode model that keeps trying to save the plan with a write tool. Failed before
/// the fix it was committed with.
/// </summary>
public sealed class PlanDeniedWriteLoopTests : IDisposable
{
    private const string PlanText = RegressionFixtures.PlanText;

    private AgentTestHost? _host;

    private AgentTestHost Host(FuncLlm llm, int files = 0)
    {
        _host = new AgentTestHost(llmClient: llm);
        RegressionFixtures.SeedFiles(_host, files);
        return _host;
    }

    /// <summary>
    /// Cause 2. The model tries to save the plan itself with a write tool (denied in Plan mode) and reads a
    /// file in the same round. The successful read reset the failure counter every round, so nothing stopped
    /// the turn before the 120-round ceiling.
    /// </summary>
    [Fact]
    public async Task DeniedWriteNextToASuccessfulRead_IsStoppedAfterAFewRounds()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text(PlanText)
            : llm.Calls(
                ("write_file", $"{{\"path\":\"plans/my-plan.md\",\"content\":\"draft {i}\"}}"),
                ("read_file", $"{{\"path\":\"src/file{i}.txt\"}}")));
        var host = Host(llm, files: 200);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        Assert.Null(run.Failure);
        Assert.InRange(run.LlmCalls, 2, 10);
        Assert.Single(run.TerminalEvents);
        Assert.False(File.Exists(Path.Combine(host.Workspace, "plans", "my-plan.md")));
        Assert.Contains("reddedildi", run.Text);
        Assert.Equal("denied_tools", run.StopReason);
        // The plan the user asked for is still delivered from what was gathered.
        Assert.Contains(run.ToolResults, t => t.ToolName == "save_plan" && t.Success);
    }

    /// <summary>The denied write tells the model what to do instead, so a real model has a way out.</summary>
    [Fact]
    public async Task DeniedWriteInPlanMode_ExplainsThatThePlanIsSavedFromTheAnswer()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => i == 0
            ? llm.Calls(("write_file", "{\"path\":\"plans/my-plan.md\",\"content\":\"draft\"}"))
            : FuncLlm.Text(PlanText));
        var host = Host(llm);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        var denied = Assert.Single(run.ToolResults, t => t.ToolName == "write_file");
        Assert.False(denied.Allowed);
        Assert.Contains("PLAN MODE", denied.ResultContent);
        Assert.Contains("saves it", denied.ResultContent);
        Assert.Equal(2, run.LlmCalls);
        Assert.Contains(run.ToolResults, t => t.ToolName == "save_plan" && t.Success);
    }

    public void Dispose() => _host?.Dispose();
}
