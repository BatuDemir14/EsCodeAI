using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Plan mode followed by "Build Plan": the plan a Plan-mode turn saved is executed in Agent mode. Covers the
/// well-behaved hand-over and the ways an execution turn can spin (writing plan files again, narrating
/// instead of writing).
/// </summary>
public sealed class ApprovedPlanExecutionLoopTests : IDisposable
{
    private const string PlanText = RegressionFixtures.PlanText;

    private AgentTestHost? _host;

    private AgentTestHost Host(FuncLlm llm)
    {
        _host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm);
        return _host;
    }

    private static string RelativePlanPath(AgentTestHost host) =>
        "plans/" + Path.GetFileName(Assert.Single(RegressionFixtures.PlanFiles(host)));

    [Fact]
    public async Task PlanTurn_ThenBuildPlan_WritesTheFilesAndMarksThePlanComplete()
    {
        FuncLlm llm = null!;
        int call = 0;
        llm = new FuncLlm((_, _) => call++ switch
        {
            0 => FuncLlm.Text(PlanText),
            1 => llm.Calls(
                ("write_file", "{\"path\":\"src/app.ts\",\"content\":\"export const app = 1;\"}"),
                ("write_file", "{\"path\":\"src/app.test.ts\",\"content\":\"import { app } from './app';\"}")),
            _ => FuncLlm.Text("Created src/app.ts and src/app.test.ts as the approved plan describes.")
        });
        var host = Host(llm);

        var planRun = await host.RunTurnAsync(llm, "plan", "Plan the feature", sessionId: "build-plan");
        var planPath = RelativePlanPath(host);
        var buildRun = await host.RunTurnAsync(
            llm, "agent", $"Planı onayladım ({planPath}).", sessionId: "build-plan", approvedPlanPath: planPath);

        Assert.Null(planRun.Failure);
        Assert.Null(buildRun.Failure);
        Assert.Equal(1, planRun.LlmCalls);
        Assert.Equal(2, buildRun.LlmCalls);
        Assert.Equal("done", buildRun.Events[^1].Type);
        Assert.Null(buildRun.StopReason);
        Assert.Equal(AgentTaskStatus.Completed, buildRun.JobStatus);
        Assert.Equal("export const app = 1;", host.ReadFile("src/app.ts"));
        Assert.Contains(buildRun.ToolResults, t => t.ToolName == "update_plan" && t.Success);
        Assert.Contains("Status: Complete", host.ReadFile(planPath));
        Assert.Single(RegressionFixtures.PlanFiles(host)); // no second plan file
        Assert.Equal("user,assistant,user,assistant", buildRun.Roles);
        // The execution turn is told to build, with the plan in its system prompt.
        Assert.Contains("APPROVED PLAN EXECUTION", llm.Requests[1].Messages[0].Content);
    }

    /// <summary>
    /// The plan guard refuses writes into plans/ during execution. Next to a successful read in every round
    /// the refusals never formed a streak, so this ran to the 120-round ceiling before issue #38.
    /// </summary>
    [Fact]
    public async Task ExecutionThatKeepsRewritingThePlanFile_IsStoppedByTheDeniedCallLimit()
    {
        FuncLlm llm = null!;
        int call = 0;
        llm = new FuncLlm((_, req) =>
        {
            int i = call++;
            if (i == 0) return FuncLlm.Text(PlanText);
            if (req.Tools is null) return FuncLlm.Text("Nothing was built.");
            return llm.Calls(
                ("write_file", $"{{\"path\":\"plans/revised-{i}.md\",\"content\":\"# Revised plan {i}\"}}"),
                ("list_directory", $"{{\"path\":\"src{i}\"}}"),
                ("read_file", "{\"path\":\"README.md\",\"startLine\":" + i + "}"));
        });
        var host = Host(llm);
        host.WriteFile("README.md", string.Join("\n", Enumerable.Range(0, 200).Select(n => $"line {n}")));

        await host.RunTurnAsync(llm, "plan", "Plan the feature", sessionId: "build-loop");
        var planPath = RelativePlanPath(host);
        var buildRun = await host.RunTurnAsync(
            llm, "agent", $"Planı onayladım ({planPath}).", sessionId: "build-loop", approvedPlanPath: planPath);

        Assert.Null(buildRun.Failure);
        Assert.Single(buildRun.TerminalEvents);
        Assert.Equal("denied_tools", buildRun.StopReason);
        Assert.Equal(8, buildRun.ToolResults.Count(t => t.ToolName == "write_file" && !t.Allowed));
        Assert.Equal(8, buildRun.LlmCalls);
        Assert.Contains("reddedildi", buildRun.Text);
        Assert.Single(RegressionFixtures.PlanFiles(host));
        Assert.Contains("Status: In progress", host.ReadFile(planPath));
        Assert.Equal(AgentTaskStatus.Paused, buildRun.JobStatus);
    }

    [Fact]
    public async Task ExecutionThatOnlyNarrates_IsPushedTwice_ThenPausedWithAReason()
    {
        int call = 0;
        var llm = new FuncLlm((_, _) => call++ == 0
            ? FuncLlm.Text(PlanText)
            : FuncLlm.Text("Planı uygulamaya hazırım. Başlamak için onay vermeniz yeterlidir."));
        var host = Host(llm);

        await host.RunTurnAsync(llm, "plan", "Plan the feature", sessionId: "build-narrate");
        var planPath = RelativePlanPath(host);
        var buildRun = await host.RunTurnAsync(
            llm, "agent", $"Planı onayladım ({planPath}).", sessionId: "build-narrate", approvedPlanPath: planPath);

        Assert.Null(buildRun.Failure);
        Assert.Single(buildRun.TerminalEvents);
        Assert.Equal("plan_not_executed", buildRun.StopReason);
        Assert.Equal(4, buildRun.LlmCalls); // the answer, two pushes, the status summary
        Assert.Contains("Plan duraklatıldı", buildRun.Text);
        Assert.Equal(AgentTaskStatus.Paused, buildRun.JobStatus);
        Assert.Contains("Status: In progress", host.ReadFile(planPath));
    }

    [Fact]
    public async Task PlanTextPassedInsteadOfAPath_IsStoredAndExecuted()
    {
        FuncLlm llm = null!;
        int call = 0;
        llm = new FuncLlm((_, _) => call++ switch
        {
            0 => llm.Calls(
                ("write_file", "{\"path\":\"src/app.ts\",\"content\":\"export const app = 1;\"}"),
                ("write_file", "{\"path\":\"src/app.test.ts\",\"content\":\"import { app } from './app';\"}")),
            _ => FuncLlm.Text("Created src/app.ts and src/app.test.ts as the approved plan describes.")
        });
        var host = Host(llm);

        var run = await host.RunTurnAsync(llm, "agent", "Planı onayladım.", planToExecute: PlanText);

        Assert.Null(run.Failure);
        Assert.Equal("done", run.Events[^1].Type);
        Assert.Null(run.StopReason);
        var plan = Assert.Single(RegressionFixtures.PlanFiles(host));
        Assert.StartsWith("approved-plan-", Path.GetFileName(plan));
        Assert.Contains("Status: Complete", File.ReadAllText(plan));
        Assert.True(File.Exists(Path.Combine(host.Workspace, "src", "app.test.ts")));
    }

    public void Dispose() => _host?.Dispose();
}
