using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Issue #38, cause 1: a read-only turn never had to converge. Failed before the fix it was committed with.
/// </summary>
public sealed class PlanRoundBudgetLoopTests : IDisposable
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
    /// Cause 1. A read-only turn never has to converge: every read of a file not seen before counted as
    /// "forward progress", so the round budget kept extending itself up to 120 model calls and the turn
    /// then ended without a plan.
    /// </summary>
    [Fact]
    public async Task EndlessDistinctReads_StopAtTheRoundBudget_AndStillDeliverAPlan()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text(PlanText)
            : llm.Calls(("read_file", $"{{\"path\":\"src/file{i}.txt\"}}")));
        var host = Host(llm, files: 200);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        Assert.Null(run.Failure);
        Assert.InRange(run.LlmCalls, 2, 19); // 18 tool rounds + one tool-less call that writes the plan
        Assert.Single(run.TerminalEvents);
        Assert.Equal("done", run.Events[^1].Type);
        Assert.Contains("## Tasks", run.Text);
        Assert.Contains(run.ToolResults, t => t.ToolName == "save_plan" && t.Success);
        Assert.Single(Directory.GetFiles(Path.Combine(host.Workspace, "plans"), "*.md"));
        Assert.Contains("sınırına ulaşıldı", run.Text);
        Assert.Equal(AgentTaskStatus.Paused, run.JobStatus);
        Assert.Equal("round_limit", run.StopReason);
    }

    public void Dispose() => _host?.Dispose();
}
