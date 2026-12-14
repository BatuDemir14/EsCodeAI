using EsCode.Application.Services.Agent;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Termination property: whatever a model does, a turn finishes within its limits and tells the client
/// exactly once that it is over. Checked for many seeded random models (see <see cref="RandomModelScript"/>)
/// in every mode. Seeds are fixed, nothing sleeps, and a failure names the seed that reproduces it.
/// </summary>
public sealed class TurnTerminationPropertyTests
{
    private const int MaxRounds = 10;
    private const int MaxToolCalls = 12;
    private const int MaxDeniedToolCalls = 4;
    private const int SeedsPerBlock = 10;

    private static readonly string[] KnownStopReasons =
    [
        TurnStopReasons.RoundLimit, TurnStopReasons.ToolCallLimit, TurnStopReasons.RepeatedToolCall,
        TurnStopReasons.RepeatedFailure, TurnStopReasons.ToolFailures, TurnStopReasons.DeniedTools,
        TurnStopReasons.FileOscillation, TurnStopReasons.NoProgress, TurnStopReasons.PlanNotExecuted,
        TurnStopReasons.EmptyResponse
    ];

    public static TheoryData<string, int> Blocks()
    {
        var data = new TheoryData<string, int>();
        foreach (var mode in RegressionModes.All)
        {
            for (int block = 0; block < 2; block++)
            {
                data.Add(mode, block);
            }
        }
        return data;
    }

    private static async Task<AgentTestHost> HostAsync(SwitchingLlm llm)
    {
        var host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm);
        RegressionFixtures.SeedFiles(host, 3);
        await RegressionModes.RegisterCustomModesAsync(host);
        await host.UpdateSettingsAsync(s =>
        {
            s.MaxModelRoundsPerTurn = MaxRounds;
            s.MaxToolCallsPerTurn = MaxToolCalls;
            s.MaxDeniedToolCalls = MaxDeniedToolCalls;
        });
        return host;
    }

    private static int Seed(string modeId, int block, int n) =>
        (Array.IndexOf(RegressionModes.All, modeId) * 1000) + (block * SeedsPerBlock) + n;

    [Theory]
    [MemberData(nameof(Blocks))]
    public async Task EveryRandomTurn_EndsWithinItsLimits_WithExactlyOneTerminalEvent(string modeId, int block)
    {
        var llm = new SwitchingLlm();
        using var host = await HostAsync(llm);
        int totalLlmCalls = 0;
        var outcomes = new HashSet<string>();

        for (int n = 0; n < SeedsPerBlock; n++)
        {
            int seed = Seed(modeId, block, n);
            var script = new RandomModelScript(seed);
            llm.Current = script.Llm;
            // Verification of written files fails now and then, which adds repair rounds.
            host.Verifier.Enqueue(executed: true, passed: seed % 3 != 0, summary: "seeded check");

            var run = await host.RunTurnAsync(script.Llm, modeId, "Do something useful", sessionId: $"prop-{seed}");

            string label = $"mode={modeId} seed={seed} events={run.Sequence}";
            totalLlmCalls += run.LlmCalls;
            outcomes.Add(run.Events[^1].Type == "error" ? "error" : run.StopReason ?? "completed");
            Assert.True(run.Failure is null, $"{label} failure={run.Failure}");
            Assert.True(run.TerminalEvents.Count == 1, label);
            Assert.True(run.Events[^1].Type is "done" or "error", label);
            Assert.Equal("session", run.Events[0].Type);

            // Rounds: the cap, plus at most one closing call and one delivery summary.
            Assert.True(run.LlmCalls <= MaxRounds + 2, $"{label} llmCalls={run.LlmCalls}");
            int modelToolCalls = run.ToolResults.Count(t => t.ToolName is not ("verify_changes" or "save_plan" or "update_plan"));
            Assert.True(modelToolCalls <= MaxToolCalls, $"{label} toolCalls={modelToolCalls}");

            Assert.True(
                run.JobStatus is AgentTaskStatus.Completed or AgentTaskStatus.Paused or AgentTaskStatus.Failed or AgentTaskStatus.WaitingForApproval,
                $"{label} job={run.JobStatus}");

            if (run.Events[^1].Type == "done")
            {
                Assert.True(run.StopReason is null || KnownStopReasons.Contains(run.StopReason), $"{label} stop={run.StopReason}");
                Assert.EndsWith("assistant", run.Roles);
                Assert.Equal("usage", run.Events[^2].Type);
                Assert.False(string.IsNullOrWhiteSpace(run.LastAssistantContent), label); // never a silent end
                bool paused = run.JobStatus == AgentTaskStatus.Paused;
                bool limitReason = run.StopReason is not (null or TurnStopReasons.EmptyResponse);
                Assert.True(paused == limitReason, $"{label} job={run.JobStatus} stop={run.StopReason}");
            }
            else
            {
                Assert.Equal(AgentTaskStatus.Failed, run.JobStatus);
                Assert.NotNull(run.Events[^1].Error);
            }

            // Tool blocks of the text protocol never reach the user.
            Assert.DoesNotContain("<tool_call", run.Text);
            if (RegressionModes.ReadOnly.Contains(modeId))
            {
                Assert.False(Directory.Exists(Path.Combine(host.Workspace, "out")), label);
                Assert.DoesNotContain(run.Events, e => e.Type == "diff_created");
            }
        }

        // Guards against a vacuous run: the scripted models really were driven, through different endings.
        Assert.True(totalLlmCalls >= SeedsPerBlock * 3, $"only {totalLlmCalls} model calls");
        Assert.True(outcomes.Count >= 3, "outcomes: " + string.Join(",", outcomes));
        Assert.Contains(TurnStopReasons.RoundLimit, outcomes);
        Assert.Contains(TurnStopReasons.ToolCallLimit, outcomes);
        if (RegressionModes.ReadOnly.Contains(modeId))
        {
            Assert.Contains(TurnStopReasons.DeniedTools, outcomes);
        }
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task EveryRandomTurnThatIsCancelled_EndsWithoutAnException_AndNeverStaysRunning(string modeId)
    {
        var llm = new SwitchingLlm();
        using var host = await HostAsync(llm);
        int cancelled = 0;

        for (int n = 0; n < SeedsPerBlock; n++)
        {
            int seed = Seed(modeId, 9, n);
            var script = new RandomModelScript(seed);
            llm.Current = script.Llm;
            using var cts = new CancellationTokenSource();
            int cancelAtCall = seed % 6;
            script.Llm.AfterChunk = (call, _) =>
            {
                if (call == cancelAtCall) cts.Cancel();
            };

            var run = await host.RunTurnAsync(script.Llm, modeId, "Do something useful", sessionId: $"prop-cancel-{seed}", ct: cts.Token);

            string label = $"mode={modeId} seed={seed} cancelAt={cancelAtCall} events={run.Sequence}";
            Assert.True(run.Failure is null, $"{label} failure={run.Failure}");
            Assert.True(run.TerminalEvents.Count <= 1, label);
            Assert.True(run.LlmCalls <= MaxRounds + 2, label);
            Assert.True(run.JobStatus is not (AgentTaskStatus.Running or AgentTaskStatus.Pending), $"{label} job={run.JobStatus}");
            if (run.TerminalEvents.Count == 0)
            {
                cancelled++;
                Assert.Equal(AgentTaskStatus.Cancelled, run.JobStatus);
                Assert.Equal("subagent", run.Events[^1].Type);
            }
        }

        Assert.True(cancelled >= SeedsPerBlock / 4, $"only {cancelled} turns were actually cancelled");
    }
}
