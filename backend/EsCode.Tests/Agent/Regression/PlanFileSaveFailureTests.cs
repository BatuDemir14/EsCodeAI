using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Issue #38, cause 4: a plan file that cannot be written failed the whole turn. Failed before the fix it was
/// committed with.
/// </summary>
public sealed class PlanFileSaveFailureTests : IDisposable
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
    /// Cause 4. When the plan file could not be written the whole turn threw after the plan had streamed: the
    /// UI showed an error with "retry", and every retry regenerated the plan and failed the same way.
    /// </summary>
    [Fact]
    public async Task PlanFileThatCannotBeWritten_EndsTheTurnWithTheAnswerAndANotice()
    {
        var llm = new FuncLlm((_, _) => FuncLlm.Text(PlanText));
        var host = Host(llm);
        host.WriteFile("plans", "a file where the plans folder should be");

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        Assert.Null(run.Failure);
        Assert.Equal(1, run.LlmCalls);
        Assert.Single(run.TerminalEvents);
        Assert.Equal("done", run.Events[^1].Type);
        Assert.Contains("Plan dosyası kaydedilemedi", run.Text);
        Assert.DoesNotContain(run.ToolResults, t => t.ToolName == "save_plan");
        Assert.Equal(AgentTaskStatus.Completed, run.JobStatus);
        Assert.Contains("## Tasks", run.LastAssistantContent);
    }

    public void Dispose() => _host?.Dispose();
}
