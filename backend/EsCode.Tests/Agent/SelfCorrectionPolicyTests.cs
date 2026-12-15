using EsCode.Application.Services.Agent;

namespace EsCode.Tests.Agent;

public sealed class SelfCorrectionPolicyTests : IDisposable
{
    private const string CodeDump = "Here you go:\n```json\n{\n \"a\": 1,\n \"b\": 2,\n \"c\": 3,\n \"d\": 4\n}\n```";
    private readonly AgentTestHost _host = new();
    private SelfCorrectionPolicy Policy => _host.Get<SelfCorrectionPolicy>();

    [Fact]
    public async Task PlainAnswer_NeedsNoCorrection()
    {
        var state = await _host.CreateStateAsync();
        int before = state.LlmMessages.Count;

        var (action, notice) = Policy.Apply(state, "The bug is in line 3.", 0);

        Assert.Equal(TurnLoopAction.Proceed, action);
        Assert.Null(notice);
        Assert.Equal(before, state.LlmMessages.Count);
    }

    [Fact]
    public async Task CodeDumpedIntoChat_IsPushedBackOnce_ThenAccepted()
    {
        var state = await _host.CreateStateAsync();

        var first = Policy.Apply(state, CodeDump, 0);
        var second = Policy.Apply(state, CodeDump, 1);

        Assert.Equal(TurnLoopAction.Retry, first.Action);
        Assert.Equal(CodeDump, state.LlmMessages[^2].Content);
        Assert.StartsWith("SYSTEM ENFORCEMENT:", state.LlmMessages[^1].Content);
        Assert.Equal(TurnLoopAction.Proceed, second.Action);
    }

    [Fact]
    public async Task CodeDump_IsNotCorrected_InReadOnlyMode()
    {
        var state = await _host.CreateStateAsync("ask");

        Assert.Equal(TurnLoopAction.Proceed, Policy.Apply(state, CodeDump, 0).Action);
    }

    [Fact]
    public async Task PrematurePauseAfterNewFiles_IsContinuedAutomatically_ButNotWithoutNewFiles()
    {
        const string pause = "Phase 1 done. Shall I continue with phase 2?";
        var state = await _host.CreateStateAsync();
        Assert.Equal(TurnLoopAction.Proceed, Policy.Apply(state, pause, 0).Action); // nothing written yet

        state.CreatedDiffs.Add(AgentTestHost.Diff("a.ts"));
        var continued = Policy.Apply(state, pause, 1);
        var again = Policy.Apply(state, pause, 2); // no new diff since the last continuation

        Assert.Equal(TurnLoopAction.Retry, continued.Action);
        Assert.StartsWith("AUTONOMOUS CONTINUATION:", state.LlmMessages[^1].Content);
        Assert.Equal(1, state.PrematurePauseContinuations);
        Assert.Equal(TurnLoopAction.Proceed, again.Action);
    }

    [Fact]
    public async Task ApprovedPlanWithoutAnyWrite_IsEnforcedTwice_ThenStopsWithANotice()
    {
        _host.WriteFile("plans/plan-a.md", "# Plan\n\nStatus: Draft - awaiting approval\n\n- [ ] Create `app.js`\n");
        var state = await _host.CreateStateAsync("agent", "Build the plan", approvedPlanPath: "plans/plan-a.md");
        state.FullAssistantText.Append("Please approve to begin.");

        var first = Policy.Apply(state, "Please approve to begin.", 0);
        Assert.Equal(TurnLoopAction.Retry, first.Action);
        Assert.Equal(0, state.FullAssistantText.Length); // narration removed from the answer
        Assert.StartsWith("EXECUTION ENFORCEMENT:", state.LlmMessages[^1].Content);

        Assert.Equal(TurnLoopAction.Retry, Policy.Apply(state, "Still talking.", 1).Action);
        var third = Policy.Apply(state, "Still talking.", 2);

        Assert.Equal(TurnLoopAction.Stop, third.Action);
        Assert.Contains("Plan duraklatıldı", third.Notice);
        Assert.True(state.BudgetExhausted);
    }

    [Fact]
    public async Task ApprovedPlanWithMissingDeliverables_IsRemindedOfTheMissingFiles()
    {
        _host.WriteFile("plans/plan-b.md", "# Plan\n\nStatus: Draft - awaiting approval\n\n- [ ] Create `api.json`\n- [ ] Create `web.json`\n");
        var state = await _host.CreateStateAsync("agent", "Build the plan", approvedPlanPath: "plans/plan-b.md");
        _host.WriteFile("api.json", "{}");
        state.CreatedDiffs.Add(AgentTestHost.Diff("api.json"));

        var (action, _) = Policy.Apply(state, "Everything is implemented.", 0);

        Assert.Equal(TurnLoopAction.Retry, action);
        Assert.StartsWith("INCOMPLETE PLAN DELIVERABLES:", state.LlmMessages[^1].Content);
        Assert.Contains("`web.json`", state.LlmMessages[^1].Content);
        Assert.DoesNotContain("`api.json`", state.LlmMessages[^1].Content);
    }

    public void Dispose() => _host.Dispose();
}
