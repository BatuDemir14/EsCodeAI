using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Issue #38, cause 3: the tool-less closing call of a stopped turn was not guarded. Failed before the fix it
/// was committed with.
/// </summary>
public sealed class ClosingCallFailureTests : IDisposable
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
    /// Cause 3. The tool-less wrap-up call that follows an exhausted round budget was not guarded: a provider
    /// error in it escaped the event stream as an exception and left the job "Running" forever.
    /// </summary>
    [Fact]
    public async Task ProviderErrorInTheWrapUpCall_EndsTheTurnWithDone_NotAnException()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? throw new HttpRequestException("LLM API Error (503): overloaded")
            : llm.Calls(("read_file", $"{{\"path\":\"src/file{i}.txt\"}}")));
        var host = Host(llm, files: 200);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        Assert.Null(run.Failure);
        Assert.Single(run.TerminalEvents);
        Assert.Equal("done", run.Events[^1].Type);
        Assert.Equal(AgentTaskStatus.Paused, run.JobStatus);
        Assert.Equal("user,assistant", run.Roles);
    }

    /// <summary>Cancelling while that wrap-up call streams must end the turn as cancelled, not throw.</summary>
    [Fact]
    public async Task CancellationDuringTheWrapUpCall_EndsTheTurnAsCancelled()
    {
        using var cts = new CancellationTokenSource();
        FuncLlm llm = null!;
        llm = new FuncLlm((i, req) => req.Tools is null
            ? [new LlmStreamChunk(ContentDelta: "# Plan\n"), new LlmStreamChunk(ContentDelta: "never arrives")]
            : llm.Calls(("read_file", $"{{\"path\":\"src/file{i}.txt\"}}")));
        llm.AfterChunk = (call, chunk) =>
        {
            if (llm.Requests[call].Tools is null && chunk == 0) cts.Cancel();
        };
        var host = Host(llm, files: 200);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature", ct: cts.Token);

        Assert.Null(run.Failure);
        Assert.Empty(run.TerminalEvents);
        Assert.Equal(AgentTaskStatus.Cancelled, run.JobStatus);
        Assert.Equal("subagent", run.Events[^1].Type);
    }

    public void Dispose() => _host?.Dispose();
}
