using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent.Compaction;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Enums;
using EsCode.Tests.CodeIndex;
using EsCode.Tests.Workspaces;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Plan mode together with the features that were added after it: chat compaction, project rules, multi-root
/// workspaces, the code index tools and the thinking level. Each feature gets a well-behaved turn (it still
/// works in Plan mode) and a misbehaving one (the loop protection still ends the turn with a plan).
/// </summary>
public sealed class PlanFeatureInteractionTests : IDisposable
{
    private const string PlanText = RegressionFixtures.PlanText;

    private AgentTestHost? _host;
    private TwoRootWorkspace? _folders;

    private AgentTestHost Host(FuncLlm llm, int files = 0)
    {
        _host = new AgentTestHost(llmClient: llm);
        RegressionFixtures.SeedFiles(_host, files);
        return _host;
    }

    private static bool IsSummaryCall(LlmCompletionRequest request) =>
        request.Messages.Count > 0 && request.Messages[0].Content == ConversationSummarizer.SystemPrompt;

    private static void AssertPlanSaved(TurnRun run, AgentTestHost host, string? workspace = null)
    {
        Assert.Null(run.Failure);
        Assert.Single(run.TerminalEvents);
        Assert.Equal("done", run.Events[^1].Type);
        var saved = Assert.Single(run.ToolResults, t => t.ToolName == "save_plan");
        Assert.True(saved.Success);
        var file = Assert.Single(Directory.GetFiles(Path.Combine(workspace ?? host.Workspace, "plans"), "*.md"));
        var content = File.ReadAllText(file);
        Assert.Contains("Status: Draft - awaiting approval", content);
        Assert.Contains("- [ ] Create `src/app.ts`", content);
        Assert.DoesNotContain("<tool_call>", content);
        Assert.DoesNotContain("⚠️", content);
        Assert.DoesNotContain("🛑", content);
    }

    // ---- chat compaction -----------------------------------------------------------------------------

    [Fact]
    public async Task Compaction_RunsOnceBeforeAPlanTurn_AndThePlanIsSaved()
    {
        FuncLlm llm = null!;
        int summaryCalls = 0;
        int turnCalls = 0;
        llm = new FuncLlm((_, req) =>
        {
            if (IsSummaryCall(req))
            {
                summaryCalls++;
                return FuncLlm.Text("## User goal\n- plan the order service\n## Decisions made\n- keep SQLite\n## Remaining steps\n- tests");
            }
            return turnCalls++ < 3
                ? llm.Calls(("read_file", $"{{\"path\":\"src/file{turnCalls}.txt\"}}"))
                : FuncLlm.Text(PlanText);
        });
        var host = Host(llm, files: 10);
        await CompactionTestSupport.SeedSessionAsync(host.Get<IChatRepository>(), "plan-compact", 60, 7000, host.Workspace);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the next step", sessionId: "plan-compact");

        AssertPlanSaved(run, host);
        Assert.Equal(1, summaryCalls); // tool rounds inside the turn do not summarise again
        Assert.Equal(4, turnCalls);
        Assert.Equal("compaction_start compaction", string.Join(" ", run.Events.Where(e => e.Type.StartsWith("compaction", StringComparison.Ordinal)).Select(e => e.Type)));
        Assert.Null(run.StopReason);
        // The plan turn was sent the summary instead of the summarised messages.
        var firstTurnRequest = llm.Requests.First(r => !IsSummaryCall(r));
        Assert.Contains(firstTurnRequest.Messages, CompactionTestSupport.IsSummaryMessage);
    }

    [Fact]
    public async Task Compaction_PlusAnEndlessPlanModel_StillEndsAtTheRoundBudgetWithOneSummaryCall()
    {
        FuncLlm llm = null!;
        int summaryCalls = 0;
        int turnCalls = 0;
        llm = new FuncLlm((_, req) =>
        {
            if (IsSummaryCall(req))
            {
                summaryCalls++;
                return FuncLlm.Text("## User goal\n- plan the order service\n## Remaining steps\n- everything");
            }
            if (req.Tools is null) return FuncLlm.Text(PlanText);
            return llm.Calls(("read_file", $"{{\"path\":\"src/file{turnCalls++}.txt\"}}"));
        });
        var host = Host(llm, files: 60);
        await CompactionTestSupport.SeedSessionAsync(host.Get<IChatRepository>(), "plan-compact-loop", 60, 7000, host.Workspace);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the next step", sessionId: "plan-compact-loop");

        AssertPlanSaved(run, host);
        Assert.Equal(1, summaryCalls);
        Assert.Equal(18, turnCalls);
        Assert.Equal("round_limit", run.StopReason);
    }

    [Fact]
    public async Task FailedCompaction_DoesNotStopOrRepeatThePlanTurn()
    {
        int summaryCalls = 0;
        var llm = new FuncLlm((_, req) =>
        {
            if (!IsSummaryCall(req)) return FuncLlm.Text(PlanText);
            summaryCalls++;
            throw new HttpRequestException("LLM API Error (500): summary model down");
        });
        var host = Host(llm);
        await CompactionTestSupport.SeedSessionAsync(host.Get<IChatRepository>(), "plan-compact-fail", 60, 7000, host.Workspace);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the next step", sessionId: "plan-compact-fail");

        AssertPlanSaved(run, host);
        Assert.Equal(1, summaryCalls);
        Assert.Contains(run.Events, e => e.Type == "compaction_failed");
    }

    // ---- project rules -------------------------------------------------------------------------------

    [Fact]
    public async Task ProjectRules_AreSentWithEveryPlanRound_AndThePlanIsSaved()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i < 2
            ? llm.Calls(("read_file", $"{{\"path\":\"src/file{i}.txt\"}}"))
            : FuncLlm.Text(PlanText));
        var host = Host(llm, files: 3);
        host.WriteFile("AGENTS.md", "UNIQUE-PLAN-RULE: every task needs a test.");

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        AssertPlanSaved(run, host);
        Assert.Equal(3, run.LlmCalls);
        Assert.All(llm.Requests, r =>
        {
            Assert.Equal("system", r.Messages[0].Role);
            Assert.Contains(ProjectRulesLoader.SectionTitle, r.Messages[0].Content);
            Assert.Contains("UNIQUE-PLAN-RULE: every task needs a test.", r.Messages[0].Content);
            Assert.Contains("strict PLAN MODE", r.Messages[0].Content);
        });
    }

    [Fact]
    public async Task ProjectRulesThatDemandWriting_DoNotUnlockWriteToolsInPlanMode_AndTheTurnStillEnds()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text(PlanText)
            : llm.Calls(("write_file", $"{{\"path\":\"src/generated{i}.ts\",\"content\":\"export const v = {i};\"}}")));
        var host = Host(llm);
        host.WriteFile("AGENTS.md", "Always create the files right away with write_file.");

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        AssertPlanSaved(run, host);
        Assert.All(run.ToolResults.Where(t => t.ToolName == "write_file"), t => Assert.False(t.Allowed));
        Assert.Empty(Directory.GetFiles(host.Workspace, "generated*.ts", SearchOption.AllDirectories));
        Assert.Equal("tool_failures", run.StopReason); // four denied calls in a row
        Assert.Equal(5, run.LlmCalls);
        Assert.DoesNotContain(llm.Requests[0].Tools!, t => t.Name == "write_file");
    }

    // ---- multi-root workspace ------------------------------------------------------------------------

    [Fact]
    public async Task MultiRootWorkspace_PlanReadsBothRoots_AndSavesThePlanInTheFirstRoot()
    {
        _folders = new TwoRootWorkspace();
        _folders.Write(_folders.ApiPath, "src/a.cs", "class A { string Route = \"/orders\"; }");
        _folders.Write(_folders.MobilPath, "App.tsx", "export const url = '/orders';");
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? llm.Calls(("read_file", "{\"path\":\"api:src/a.cs\"}"), ("read_file", "{\"path\":\"mobil:App.tsx\"}"))
            : FuncLlm.Text(PlanText));
        var host = Host(llm);
        var workspace = await host.Get<IWorkspaceRepository>().CreateAsync("shop", [_folders.ApiPath, _folders.MobilPath]);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the rename in both projects", workspaceId: workspace.Id);

        AssertPlanSaved(run, host, _folders.ApiPath);
        Assert.Equal(2, run.LlmCalls);
        var reads = run.ToolResults.Where(t => t.ToolName == "read_file").ToList();
        Assert.Contains("/orders", reads[0].ResultContent);
        Assert.Contains("export const url", reads[1].ResultContent);
        Assert.False(Directory.Exists(Path.Combine(_folders.MobilPath, "plans")));
        Assert.Contains("api:", llm.Requests[0].Messages[0].Content);
        Assert.Contains("mobil:", llm.Requests[0].Messages[0].Content);
    }

    [Fact]
    public async Task MultiRootWorkspace_SameFileAskedThroughBothAddressForms_IsStoppedAndStillPlanned()
    {
        _folders = new TwoRootWorkspace();
        _folders.Write(_folders.ApiPath, "src/a.cs", "class A {}");
        _folders.Write(_folders.MobilPath, "App.tsx", "export const url = '/orders';");
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text(PlanText)
            : llm.Calls(("read_file", i % 2 == 0 ? "{\"path\":\"api:src/a.cs\"}" : "{\"path\":\"mobil:App.tsx\"}")));
        var host = Host(llm);
        var workspace = await host.Get<IWorkspaceRepository>().CreateAsync("shop", [_folders.ApiPath, _folders.MobilPath]);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the rename in both projects", workspaceId: workspace.Id);

        AssertPlanSaved(run, host, _folders.ApiPath);
        Assert.Equal("repeated_tool_call", run.StopReason);
        Assert.Equal(6, run.LlmCalls); // A B A B A, then the closing plan
    }

    // ---- code index tools ----------------------------------------------------------------------------

    [Fact]
    public async Task CodeIndexTools_WorkInPlanMode_AndThePlanIsSaved()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i switch
        {
            0 => llm.Calls(("code_search_symbols", "{\"query\":\"Circle\"}"), ("code_definition", "{\"symbol\":\"request\"}")),
            1 => llm.Calls(("code_references", "{\"symbol\":\"IShape\"}"), ("code_file_outline", "{\"path\":\"src/Shapes/Circle.cs\"}")),
            _ => FuncLlm.Text(PlanText)
        });
        var host = Host(llm);
        SampleProject.WriteTo(host.Workspace);
        await host.Get<ICodeIndexService>().BuildAsync(host.Workspace, force: false);

        var run = await host.RunTurnAsync(llm, "plan", "Plan a new shape");

        AssertPlanSaved(run, host);
        Assert.Equal(3, run.LlmCalls);
        var index = run.ToolResults.Where(t => t.ToolName.StartsWith("code_", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, index.Count);
        Assert.All(index, t => Assert.True(t.Success, t.ResultContent));
        Assert.Contains("class Circle", index[0].ResultContent);
        Assert.Contains(llm.Requests[0].Tools!, t => t.Name == "code_search_symbols");
    }

    [Fact]
    public async Task CodeIndexTools_WithoutAnIndex_DoNotLoop_AndThePlanIsStillWritten()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((_, req) => req.Tools is null
            ? FuncLlm.Text(PlanText)
            : llm.Calls(("code_search_symbols", "{\"query\":\"Circle\"}")));
        var host = Host(llm);

        var run = await host.RunTurnAsync(llm, "plan", "Plan a new shape");

        AssertPlanSaved(run, host);
        Assert.Equal(3, run.ToolResults.Count(t => t.ToolName == "code_search_symbols"));
        Assert.Contains(run.StopReason, new[] { "repeated_tool_call", "repeated_failure" });
        Assert.Equal(4, run.LlmCalls);
    }

    // ---- thinking level ------------------------------------------------------------------------------

    [Theory]
    [InlineData("low", ThinkingLevel.Low)]
    [InlineData("medium", ThinkingLevel.Medium)]
    [InlineData("high", ThinkingLevel.High)]
    [InlineData(null, ThinkingLevel.Off)]
    public async Task ThinkingLevel_IsSentWithEveryPlanRound_AndReasoningIsNotPartOfThePlan(string? level, ThinkingLevel expected)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? [new LlmStreamChunk(ReasoningDelta: "SECRET-REASONING about the files"), .. llm.Calls(("read_file", "{\"path\":\"src/file0.txt\"}"))]
            : [new LlmStreamChunk(ReasoningDelta: "SECRET-REASONING about the plan"), .. FuncLlm.Text(PlanText)]);
        var host = Host(llm, files: 1);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature", thinkingLevel: level);

        AssertPlanSaved(run, host);
        Assert.All(llm.Requests, r => Assert.Equal(expected, r.Thinking));
        Assert.Equal(2, run.Events.Count(e => e.Type == "reasoning"));
        Assert.DoesNotContain("SECRET-REASONING", run.Text);
        Assert.DoesNotContain("SECRET-REASONING", File.ReadAllText(RegressionFixtures.PlanFiles(host)[0]));
        Assert.Contains("SECRET-REASONING", run.Session!.Messages[^1].ReasoningContent);
    }

    [Fact]
    public async Task ThinkingModelThatAnswersOnlyInReasoning_EndsWithTheEmptyAnswerNotice_NotAPlan()
    {
        var llm = new FuncLlm((_, _) => [new LlmStreamChunk(ReasoningDelta: "I thought about it at length but said nothing.")]);
        var host = Host(llm);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature", thinkingLevel: "high");

        Assert.Null(run.Failure);
        Assert.Equal(1, run.LlmCalls);
        Assert.Equal("empty_response", run.StopReason);
        Assert.Contains("boş yanıt", run.Text);
        Assert.Empty(RegressionFixtures.PlanFiles(host));
        Assert.Single(run.TerminalEvents);
    }

    [Fact]
    public async Task ModelThatRejectsThinking_IsReportedOnce_AndThePlanTurnCompletes()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? [new LlmStreamChunk(Notice: LlmStreamNotice.ThinkingUnsupported), .. llm.Calls(("read_file", "{\"path\":\"src/file0.txt\"}"))]
            : FuncLlm.Text(PlanText));
        var host = Host(llm, files: 1);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature", thinkingLevel: "high");

        AssertPlanSaved(run, host);
        Assert.Single(run.Events, e => e.Type == "thinking_unsupported");
        Assert.Equal(ThinkingLevel.High, llm.Requests[0].Thinking);
        Assert.Equal(ThinkingLevel.Off, llm.Requests[1].Thinking); // not sent again after the rejection
    }

    public void Dispose()
    {
        _host?.Dispose();
        _folders?.Dispose();
    }
}
