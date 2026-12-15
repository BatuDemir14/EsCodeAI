using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Issue #38, cause 5: a turn that ends without any answer text. Failed before the fix it was committed with.
/// </summary>
public sealed class EmptyAnswerTests : IDisposable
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
    /// Cause 5. An empty answer ended the turn without a word, which reads as "nothing happened" and invites
    /// sending the same request again.
    /// </summary>
    [Fact]
    public async Task EmptyModelAnswer_EndsTheTurnWithAnExplanation()
    {
        var llm = new FuncLlm((_, _) => [new LlmStreamChunk(ContentDelta: "  \n")]);
        var host = Host(llm);

        var run = await host.RunTurnAsync(llm, "plan", "Plan the feature");

        Assert.Null(run.Failure);
        Assert.Equal(1, run.LlmCalls);
        Assert.Single(run.TerminalEvents);
        Assert.Contains("boş yanıt", run.Text);
        Assert.Equal("empty_response", run.StopReason);
        Assert.Empty(RegressionFixtures.PlanFiles(host));
    }

    public void Dispose() => _host?.Dispose();
}
