using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// The per-turn limits that hold in every mode: model rounds, tool calls, repeated calls and rounds without
/// progress. Each stop ends the turn with <c>done</c>, a Turkish notice and a machine-readable reason.
/// </summary>
public sealed class GeneralLoopProtectionTests : IDisposable
{
    private AgentTestHost? _host;

    private AgentTestHost Host(FuncLlm llm, int files = 0)
    {
        _host = new AgentTestHost(llmClient: llm);
        RegressionFixtures.SeedFiles(_host, files);
        return _host;
    }

    [Fact]
    public async Task ProductiveAgentTurn_StillRunsUpToTheDefaultCapOf120Rounds()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text("Read 120 files; more remain.")
            : llm.Calls(("read_file", $"{{\"path\":\"src/file{i}.txt\"}}")));
        var host = Host(llm, files: 200);

        var run = await host.RunTurnAsync(llm, "agent", "Read everything");

        Assert.Null(run.Failure);
        Assert.Equal(121, run.LlmCalls); // 120 rounds + the status summary
        Assert.Equal("round_limit", run.StopReason);
        Assert.Contains("Maksimum güvenlik tur sınırına ulaşıldı", run.Text);
        Assert.Equal(AgentTaskStatus.Paused, run.JobStatus);
    }

    [Fact]
    public async Task RoundCap_IsConfigurable()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text("Wrote 30 modules; more remain.")
            : llm.Calls(("write_file", $"{{\"path\":\"out/m{i}.txt\",\"content\":\"module {i}\"}}")));
        var host = Host(llm);
        await host.UpdateSettingsAsync(s => s.MaxModelRoundsPerTurn = 30);

        var run = await host.RunTurnAsync(llm, "agent", "Write modules forever");

        Assert.Null(run.Failure);
        Assert.Equal(31, run.LlmCalls);
        Assert.Equal("round_limit", run.StopReason);
        Assert.Single(run.TerminalEvents);
        Assert.Equal(30, run.ToolResults.Count(t => t.ToolName == "write_file"));
    }

    [Fact]
    public async Task RoundCapBelowTheInitialBudget_IsHonoured()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text("Stopped early.")
            : llm.Calls(("read_file", $"{{\"path\":\"src/file{i}.txt\"}}")));
        var host = Host(llm, files: 20);
        await host.UpdateSettingsAsync(s => s.MaxModelRoundsPerTurn = 3);

        var run = await host.RunTurnAsync(llm, "agent", "Read everything");

        Assert.Equal(4, run.LlmCalls);
        Assert.Equal("round_limit", run.StopReason);
    }

    [Fact]
    public async Task ToolCallCap_CutsAnOversizedRound_AndStopsTheTurn()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text("Read the first files only.")
            : llm.Calls(Enumerable.Range(0, 50).Select(n => ("read_file", $"{{\"path\":\"src/file{(i * 50) + n}.txt\"}}")).ToArray()));
        var host = Host(llm, files: 120);
        await host.UpdateSettingsAsync(s => s.MaxToolCallsPerTurn = 20);

        var run = await host.RunTurnAsync(llm, "agent", "Read everything");

        Assert.Null(run.Failure);
        Assert.Equal(20, run.ToolResults.Count(t => t.ToolName == "read_file"));
        Assert.Equal(2, run.LlmCalls); // the one round + the status summary
        Assert.Equal("tool_call_limit", run.StopReason);
        Assert.Contains("Araç çağrısı sınırına ulaşıldı", run.Text);
        Assert.Single(run.TerminalEvents);
        Assert.Equal(AgentTaskStatus.Paused, run.JobStatus);
    }

    [Fact]
    public async Task ToolCallCap_AlsoAddsUpAcrossRounds()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text("Read some files.")
            : llm.Calls(
                ("read_file", $"{{\"path\":\"src/file{i * 3}.txt\"}}"),
                ("read_file", $"{{\"path\":\"src/file{(i * 3) + 1}.txt\"}}"),
                ("read_file", $"{{\"path\":\"src/file{(i * 3) + 2}.txt\"}}")));
        var host = Host(llm, files: 60);
        await host.UpdateSettingsAsync(s => s.MaxToolCallsPerTurn = 10);

        var run = await host.RunTurnAsync(llm, "agent", "Read everything");

        Assert.Equal(10, run.ToolResults.Count);
        Assert.Equal(5, run.LlmCalls); // 3 + 3 + 3 + 1 calls, then the status summary
        Assert.Equal("tool_call_limit", run.StopReason);
    }

    [Theory]
    [InlineData("agent")]
    [InlineData("plan")]
    [InlineData("ask")]
    [InlineData("debug")]
    public async Task SameCallWithReorderedArguments_IsOneCall_AndStopsAtTheThirdRepeat(string modeId)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text("Closing answer.")
            : llm.Calls(("read_file", i % 2 == 0
                ? "{\"path\":\"src/file0.txt\",\"startLine\":1}"
                : "{ \"startLine\": 1, \"path\": \"src/file0.txt\" }")));
        var host = Host(llm, files: 1);

        var run = await host.RunTurnAsync(llm, modeId, "Read the file");

        Assert.Null(run.Failure);
        Assert.Equal(3, run.ToolResults.Count(t => t.ToolName == "read_file"));
        Assert.Equal("repeated_tool_call", run.StopReason);
        Assert.Contains("Sonsuz döngü koruması", run.Text);
        Assert.Single(run.TerminalEvents);
    }

    [Theory]
    [InlineData("agent")]
    [InlineData("plan")]
    [InlineData("ask")]
    public async Task AlternatingTwoCalls_IsStoppedOnTheThirdA(string modeId)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? FuncLlm.Text("Closing answer.")
            : llm.Calls(("read_file", $"{{\"path\":\"src/file{i % 2}.txt\"}}")));
        var host = Host(llm, files: 2);

        var run = await host.RunTurnAsync(llm, modeId, "Read the files");

        Assert.Equal(5, run.ToolResults.Count(t => t.ToolName == "read_file")); // A B A B A
        Assert.Equal("repeated_tool_call", run.StopReason);
        Assert.Single(run.TerminalEvents);
    }

    [Fact]
    public async Task RepeatLimit_IsConfigurable_AndRoundsWithoutProgressStopTheTurn()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((_, req) => req.Tools is null
            ? FuncLlm.Text("Closing answer.")
            : llm.Calls(("read_file", "{\"path\":\"src/file0.txt\"}")));
        var host = Host(llm, files: 1);
        await host.UpdateSettingsAsync(s => s.MaxRepeatedToolCalls = 20);

        var run = await host.RunTurnAsync(llm, "agent", "Read the file");

        // Round 1 is new; rounds 2-6 bring nothing new, which trips the default of 5 rounds without progress.
        Assert.Equal(6, run.ToolResults.Count);
        Assert.Equal("no_progress", run.StopReason);
        Assert.Contains("İlerleme durdu", run.Text);
    }

    [Fact]
    public async Task CancellationInsideAnEndlessToolLoop_EndsTheTurnAsCancelled()
    {
        using var cts = new CancellationTokenSource();
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => llm.Calls(("read_file", $"{{\"path\":\"src/file{i}.txt\"}}")));
        llm.AfterChunk = (call, _) =>
        {
            if (call == 7) cts.Cancel();
        };
        var host = Host(llm, files: 200);

        var run = await host.RunTurnAsync(llm, "agent", "Read everything", ct: cts.Token);

        Assert.Null(run.Failure);
        Assert.Equal(8, run.LlmCalls);
        Assert.Empty(run.TerminalEvents);
        Assert.Equal(AgentTaskStatus.Cancelled, run.JobStatus);
    }

    public void Dispose() => _host?.Dispose();
}
