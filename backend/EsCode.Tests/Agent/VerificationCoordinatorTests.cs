using EsCode.Application.Interfaces;
using EsCode.Application.Services.Agent;

namespace EsCode.Tests.Agent;

public sealed class VerificationCoordinatorTests : IDisposable
{
    private const string LongAnswer = "I created the settings file and wired it into the application startup.";
    private readonly AgentTestHost _host = new(useScriptedVerifier: true);
    private IVerificationCoordinator Coordinator => _host.Get<IVerificationCoordinator>();

    private async Task<AgentTurnState> StateWithUnverifiedDiffAsync()
    {
        var state = await _host.CreateStateAsync();
        state.CreatedDiffs.Add(AgentTestHost.Diff("settings.json"));
        state.PendingUnverifiedDiffs = true;
        return state;
    }

    [Fact]
    public async Task ShouldVerify_OnlyWhenThereAreUnverifiedDiffs_InAWriteCapableMode()
    {
        var state = await _host.CreateStateAsync();
        Assert.False(Coordinator.ShouldVerify(state)); // nothing changed

        state.CreatedDiffs.Add(AgentTestHost.Diff("a.json"));
        Assert.False(Coordinator.ShouldVerify(state)); // already verified

        state.PendingUnverifiedDiffs = true;
        Assert.True(Coordinator.ShouldVerify(state));

        var askState = await _host.CreateStateAsync("ask");
        askState.CreatedDiffs.Add(AgentTestHost.Diff("a.json"));
        askState.PendingUnverifiedDiffs = true;
        Assert.False(Coordinator.ShouldVerify(askState)); // read-only mode
    }

    [Fact]
    public async Task Pass_EmitsToolEventsAndBadge_AndEndsTheTurn()
    {
        _host.Verifier.Enqueue(executed: true, passed: true, summary: "build ok");
        var state = await StateWithUnverifiedDiffAsync();

        var events = await AgentTestHost.CollectAsync(Coordinator.VerifyAsync(state, LongAnswer, 0));

        Assert.Equal("tool_start:verify_changes tool_result:verify_changes delta", AgentTestHost.Types(events));
        Assert.Equal(events[0].Tool!.CallId, events[1].Tool!.CallId);
        Assert.True(events[1].Tool!.Success);
        Assert.Equal("\n\n✅ **Doğrulama Geçti:** build ok", events[2].Text);
        Assert.False(state.PendingUnverifiedDiffs);
        Assert.False(state.LastVerificationFailed);
        Assert.False(state.VerificationRepairRequested);
        Assert.Equal("pass:fake-checker", state.VerificationOutcome);
        Assert.Empty(_host.Llm.Requests);
    }

    [Fact]
    public async Task Fail_RequestsARepairRound_WithTheCheckerOutput()
    {
        _host.Verifier.Enqueue(executed: true, passed: false, summary: "TS2339: missing property");
        var state = await StateWithUnverifiedDiffAsync();
        int messagesBefore = state.LlmMessages.Count;

        var events = await AgentTestHost.CollectAsync(Coordinator.VerifyAsync(state, LongAnswer, 0));

        Assert.Equal("tool_start:verify_changes tool_result:verify_changes", AgentTestHost.Types(events));
        Assert.False(events[1].Tool!.Success);
        Assert.True(state.VerificationRepairRequested);
        Assert.True(state.LastVerificationFailed);
        Assert.True(state.PendingUnverifiedDiffs);
        Assert.Equal(1, state.VerificationFixCycles);
        Assert.Equal("fail:fake-checker", state.VerificationOutcome);
        Assert.Equal(messagesBefore + 2, state.LlmMessages.Count);
        Assert.Equal(LongAnswer, state.LlmMessages[^2].Content);
        Assert.StartsWith("AUTOMATIC VERIFICATION FAILED (attempt 1/4, fake-checker):\nTS2339: missing property", state.LlmMessages[^1].Content);
    }

    [Fact]
    public async Task Fail_AfterAllFixCyclesAreUsed_WarnsInsteadOfLooping()
    {
        _host.Verifier.Enqueue(executed: true, passed: false, summary: "still broken");
        var state = await StateWithUnverifiedDiffAsync();
        state.VerificationFixCycles = AgentTurnState.MaxVerificationFixCycles;

        var events = await AgentTestHost.CollectAsync(Coordinator.VerifyAsync(state, LongAnswer, 0));

        Assert.Equal("tool_start:verify_changes tool_result:verify_changes delta", AgentTestHost.Types(events));
        Assert.Contains("Doğrulama hatası giderilemedi (fake-checker)", events[2].Text);
        Assert.False(state.VerificationRepairRequested);
        Assert.True(state.LastVerificationFailed);
        Assert.Equal(AgentTurnState.MaxVerificationFixCycles, state.VerificationFixCycles);
    }

    [Fact]
    public async Task Pass_WithATooShortAnswer_AsksTheModelForADeliverySummary()
    {
        _host.Verifier.Enqueue(executed: true, passed: true, summary: "build ok");
        _host.Llm.EnqueueText("Built settings.json; build passed; run with npm start.");
        var state = await StateWithUnverifiedDiffAsync();
        state.FullAssistantText.Append("Done.");

        var events = await AgentTestHost.CollectAsync(Coordinator.VerifyAsync(state, "Done.", 0));

        Assert.Equal("tool_start:verify_changes tool_result:verify_changes delta delta", AgentTestHost.Types(events));
        Assert.Equal("\n\n", events[2].Text);
        Assert.Equal("Built settings.json; build passed; run with npm start.", events[3].Text);
        var request = Assert.Single(_host.Llm.Requests);
        Assert.Null(request.Tools);
        Assert.Equal(600, request.MaxTokens);
        Assert.StartsWith("ALL EDITS AND AUTOMATIC VERIFICATION SUCCEEDED (build ok)", request.Messages[^1].Content);
    }

    [Fact]
    public async Task Pass_WithATooShortAnswer_AndASilentModel_FallsBackToABuiltInSummary()
    {
        _host.Verifier.Enqueue(executed: true, passed: true, summary: "build ok");
        var state = await StateWithUnverifiedDiffAsync();

        var events = await AgentTestHost.CollectAsync(Coordinator.VerifyAsync(state, string.Empty, 0));

        Assert.Equal("tool_start:verify_changes tool_result:verify_changes delta", AgentTestHost.Types(events));
        Assert.StartsWith("✅ **Tamamlandı ve Doğrulandı:** 1 dosya güncellendi (`settings.json`)", events[2].Text);
    }

    [Fact]
    public async Task SkippedForMissingTerminalApproval_TellsTheUserNothingWasBuilt()
    {
        _host.Verifier.Enqueue(executed: false, passed: true, summary: "Skipped: terminal approval not granted");
        var state = await StateWithUnverifiedDiffAsync();

        var events = await AgentTestHost.CollectAsync(Coordinator.VerifyAsync(state, LongAnswer, 0));

        Assert.Contains("Derleme/Test Doğrulaması Çalıştırılmadı", events[^1].Text);
        Assert.Equal("deferred:fake-checker", state.VerificationOutcome);
        Assert.Empty(_host.Llm.Requests);
    }

    public void Dispose() => _host.Dispose();
}
