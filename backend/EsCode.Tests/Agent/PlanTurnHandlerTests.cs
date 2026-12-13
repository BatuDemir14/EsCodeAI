using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent;

public sealed class PlanTurnHandlerTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private PlanTurnHandler Handler => _host.Get<PlanTurnHandler>();

    [Theory]
    [InlineData("../outside.md")]
    [InlineData("plans/../secrets.md")]
    [InlineData("docs/plan.md")]
    [InlineData("plans/plan.txt")]
    public async Task ResolveApprovedPlan_RejectsPathsOutsidePlansFolder(string path)
    {
        var mode = await _host.Get<EsCode.Application.Interfaces.IModePolicyService>().GetModeAsync("agent");
        var request = new ChatTurnRequest("s", "build", "agent", null, null, _host.Workspace, ApprovedPlanPath: path);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Handler.ResolveApprovedPlanAsync(request, mode, new ChatSession(), _host.Workspace));

        Assert.Contains("plans/ folder", ex.Message);
    }

    [Fact]
    public async Task ResolveApprovedPlan_ReadsThePlan_OnlyInAgentMode()
    {
        _host.WriteFile("plans/plan-a.md", "# Plan A");
        var modes = _host.Get<EsCode.Application.Interfaces.IModePolicyService>();
        var request = new ChatTurnRequest("s", "build", "agent", null, null, _host.Workspace, ApprovedPlanPath: "plans/plan-a.md");

        var agent = await Handler.ResolveApprovedPlanAsync(request, await modes.GetModeAsync("agent"), new ChatSession(), _host.Workspace);
        var ask = await Handler.ResolveApprovedPlanAsync(request, await modes.GetModeAsync("ask"), new ChatSession(), _host.Workspace);

        Assert.True(agent.IsApprovedPlanExecution);
        Assert.Equal("plans/plan-a.md", agent.Path);
        Assert.Equal("# Plan A", agent.Content);
        Assert.False(ask.IsApprovedPlanExecution);
    }

    [Fact]
    public async Task BeginApprovedPlanExecution_MarksPlanInProgress_AndReturnsThePromptBlock()
    {
        _host.WriteFile("plans/plan-a.md", "# Plan A\n\nStatus: Draft - awaiting approval\n\n- [ ] Create `app.js`\n");

        var state = await _host.CreateStateAsync("agent", "Build it", approvedPlanPath: "plans/plan-a.md");

        Assert.Contains("Status: In progress", _host.ReadFile("plans/plan-a.md"));
        Assert.Contains("APPROVED PLAN TO IMPLEMENT (plans/plan-a.md):", state.SystemPrompt);
        Assert.Contains("- [ ] Create `app.js`", state.SystemPrompt);
        Assert.True(state.ApprovedPlanCreated);
        Assert.Equal(40, state.MaxIterations);

        var plain = await _host.CreateStateAsync("agent", "Fix a typo");
        Assert.DoesNotContain("APPROVED PLAN", plain.SystemPrompt);
        Assert.Equal(string.Empty, await Handler.BeginApprovedPlanExecutionAsync(plain));
    }

    [Fact]
    public async Task SaveGeneratedPlan_WritesCleanMarkdown_AndEmitsSavePlanEvents()
    {
        var state = await _host.CreateStateAsync("plan", "Design a todo app");
        state.FullAssistantText.Append("# Todo Plan\n\n## Phase 1\n- [ ] Create `index.html`\n- [ ] Create `app.js` with the list logic and storage.\n\nPlan saved under `plans/made-up.md`. Please approve to begin.\n");

        var events = await AgentTestHost.CollectAsync(Handler.SaveGeneratedPlanAsync(state));

        Assert.Equal("tool_start:save_plan tool_result:save_plan delta", AgentTestHost.Types(events));
        Assert.NotNull(state.GeneratedPlanPath);
        Assert.StartsWith("plans/plan-", state.GeneratedPlanPath);
        Assert.Equal($"\n\nPlan dosyası: `{state.GeneratedPlanPath}`", events[2].Text);
        var saved = _host.ReadFile(state.GeneratedPlanPath!);
        Assert.StartsWith("# Implementation Plan: Design a todo app", saved);
        Assert.Contains("Status: Draft - awaiting approval", saved);
        Assert.Contains("- [ ] Create `index.html`", saved);
        Assert.DoesNotContain("made-up.md", saved);
        Assert.DoesNotContain("made-up.md", state.FullAssistantText.ToString());
    }

    [Fact]
    public async Task SaveGeneratedPlan_DoesNothing_OutsidePlanMode_OrForShortAnswers()
    {
        var agentState = await _host.CreateStateAsync("agent", "Design");
        agentState.FullAssistantText.Append(new string('x', 300));
        var shortPlan = await _host.CreateStateAsync("plan", "Design");
        shortPlan.FullAssistantText.Append("Too short.");

        Assert.Empty(await AgentTestHost.CollectAsync(Handler.SaveGeneratedPlanAsync(agentState)));
        Assert.Empty(await AgentTestHost.CollectAsync(Handler.SaveGeneratedPlanAsync(shortPlan)));
        Assert.False(Directory.Exists(Path.Combine(_host.Workspace, "plans")));
    }

    [Fact]
    public async Task CompleteApprovedPlan_OnlyWhenAllDeliverablesExist_AndVerificationDidNotFail()
    {
        _host.WriteFile("plans/plan-a.md", "# Plan A\n\nStatus: Draft - awaiting approval\n\n- [ ] Create `app.js`\n");
        var state = await _host.CreateStateAsync("agent", "Build it", approvedPlanPath: "plans/plan-a.md");

        Assert.Empty(await AgentTestHost.CollectAsync(Handler.CompleteApprovedPlanAsync(state))); // nothing written

        _host.WriteFile("app.js", "console.log(1);");
        state.CreatedDiffs.Add(AgentTestHost.Diff("app.js"));
        state.LastVerificationFailed = true;
        Assert.Empty(await AgentTestHost.CollectAsync(Handler.CompleteApprovedPlanAsync(state))); // unverified
        Assert.DoesNotContain("Status: Complete", _host.ReadFile("plans/plan-a.md"));

        state.LastVerificationFailed = false;
        var events = await AgentTestHost.CollectAsync(Handler.CompleteApprovedPlanAsync(state));

        Assert.Equal("tool_start:update_plan tool_result:update_plan", AgentTestHost.Types(events));
        Assert.Contains("Status: Complete", _host.ReadFile("plans/plan-a.md"));
    }

    public void Dispose() => _host.Dispose();
}
