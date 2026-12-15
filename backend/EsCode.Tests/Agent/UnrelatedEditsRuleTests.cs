namespace EsCode.Tests.Agent;

/// <summary>Agent mode tells the model not to touch unrelated content, in the cached (stable) prompt part.</summary>
public sealed class UnrelatedEditsRuleTests : IDisposable
{
    private const string Rule = "7. SCOPE OF EDITS: change only what the task needs.";

    private readonly AgentTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task AgentMode_HasTheRuleInTheStablePrefix_ThatStaysIdenticalAcrossTurns()
    {
        var first = await _host.CreateStateAsync("agent", "Add a score counter");
        var second = await _host.CreateStateAsync("agent", "Now make the snake faster");

        var stable = first.SystemPrompt[..first.SystemPromptStableLength];
        Assert.Contains(Rule, stable);
        Assert.Contains("leave unrelated content (names, versions, formatting, comments;", stable);
        Assert.Equal(stable, second.SystemPrompt[..second.SystemPromptStableLength]);
    }

    [Fact]
    public async Task ReadOnlyModes_DoNotGetTheRule()
    {
        var ask = await _host.CreateStateAsync("ask", "Explain the project");

        Assert.DoesNotContain(Rule, ask.SystemPrompt);
    }
}
