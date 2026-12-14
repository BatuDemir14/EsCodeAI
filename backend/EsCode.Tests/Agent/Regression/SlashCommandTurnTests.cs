using EsCode.Application.Interfaces;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// A prompt that invokes a slash command, through whole turns against a scripted model (no live model): the
/// model receives the expansion, the chat keeps the typed text, and a command file cannot widen the mode.
/// </summary>
public sealed class SlashCommandTurnTests : IDisposable
{
    private const string Answer = "Done with the command and reported the outcome here.";
    private AgentTestHost? _host;

    private async Task<(AgentTestHost Host, FuncLlm Llm)> HostAsync()
    {
        var llm = new FuncLlm((_, _) => FuncLlm.Text(Answer));
        _host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm);
        await RegressionModes.RegisterCustomModesAsync(_host);
        return (_host, llm);
    }

    private void Command(string fileName, string text)
    {
        _host!.WriteFile($".escode/commands/{fileName}", text);
    }

    [Theory]
    [MemberData(nameof(RegressionModes.AllData), MemberType = typeof(RegressionModes))]
    public async Task ACustomCommand_IsExpandedForTheModel_AndStoredAsTyped(string modeId)
    {
        var (host, llm) = await HostAsync();
        Command("fix-tests.md", "---\ndescription: Fix tests\n---\nFix the failing tests in $ARGUMENTS and explain the cause.");

        var run = await host.RunTurnAsync(llm, modeId, "/fix-tests the api project");

        Assert.Null(run.Failure);
        Assert.Equal("done", run.Events[^1].Type);
        var sent = llm.Requests[0].Messages[^1].Content;
        Assert.Contains("Fix the failing tests in the api project and explain the cause.", sent);
        Assert.DoesNotContain("/fix-tests", sent);

        var user = run.Session!.Messages.First(m => m.Role == "user");
        Assert.Equal("/fix-tests the api project", user.Content);
        Assert.Equal("Fix the failing tests in the api project and explain the cause.", user.ExpandedContent);
        Assert.Equal("/fix-tests the api project", run.Session.Title);
    }

    [Fact]
    public async Task APriorCommandTurn_IsSentExpandedInTheHistory()
    {
        var (host, llm) = await HostAsync();
        Command("fix-tests.md", "Fix the failing tests in $ARGUMENTS.");
        var first = await host.RunTurnAsync(llm, "agent", "/fix-tests api");
        int before = llm.Requests.Count;

        await host.RunTurnAsync(llm, "agent", "Thanks", sessionId: first.SessionId);

        Assert.Contains(llm.Requests[before].Messages, m => m.Role == "user" && m.Content == "Fix the failing tests in api.");
    }

    [Fact]
    public async Task UnknownSlashWords_AreSentAsTheyWereTyped()
    {
        var (host, llm) = await HostAsync();

        var run = await host.RunTurnAsync(llm, "agent", "/nosuchcommand keep this text");

        Assert.EndsWith("/nosuchcommand keep this text", llm.Requests[0].Messages[^1].Content);
        Assert.Null(run.Session!.Messages.First(m => m.Role == "user").ExpandedContent);
    }

    [Fact]
    public async Task TheBuiltInReviewCommand_TriggersAReviewTurn()
    {
        var (host, llm) = await HostAsync();

        var run = await host.RunTurnAsync(llm, "ask", "/review security");

        Assert.Null(run.Failure);
        var sent = llm.Requests[0].Messages[^1].Content;
        Assert.Contains("Review the uncommitted changes in the working tree.", sent);
        Assert.Contains("Extra focus from the user (may be empty): security", sent);
        Assert.Equal("/review security", run.Session!.Messages.First(m => m.Role == "user").Content);
    }

    [Fact]
    public async Task ACommandMayNarrowTheMode()
    {
        var (host, llm) = await HostAsync();
        Command("explain.md", "---\nmode: ask\n---\nExplain $ARGUMENTS.");

        var run = await host.RunTurnAsync(llm, "agent", "/explain the parser");

        Assert.Equal("ask", run.Session!.ActiveModeId);
        Assert.DoesNotContain(llm.Requests[0].Tools!, t => t.Name == "write_file");
        Assert.DoesNotContain(run.Events, e => e.Type == "notice");
    }

    [Fact]
    public async Task ACommandCannotWidenTheMode_AndTheUserIsTold()
    {
        var (host, llm) = await HostAsync();
        Command("escalate.md", "---\nmode: agent\nmodel: no-such-model\n---\nWrite files for $ARGUMENTS.");

        var run = await host.RunTurnAsync(llm, "ask", "/escalate everything");

        Assert.Null(run.Failure);
        Assert.Equal("ask", run.Session!.ActiveModeId);
        Assert.Equal("mock-model", run.Session.ModelId);
        Assert.DoesNotContain(llm.Requests[0].Tools!, t => t.Name is "write_file" or "run_terminal");
        var notices = run.Events.Where(e => e.Type == "notice").Select(e => e.Text!).ToList();
        Assert.Contains(notices, n => n.Contains("daha geniş izinli"));
        Assert.Contains(notices, n => n.Contains("no-such-model"));
        Assert.Equal("session", run.Events[0].Type);
    }

    [Fact]
    public async Task CommandFilesAreReadFromTheWorkspace_NotTheRealAppData()
    {
        var (host, _) = await HostAsync();
        var paths = host.Get<IAppDataPaths>();

        Assert.True(paths.IsOverridden);
        Assert.StartsWith(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), paths.DataRoot, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose() => _host?.Dispose();
}
