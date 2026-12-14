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

    /// <summary>A command in the user's own commands directory (the test host's temp data directory).</summary>
    private void UserCommand(string fileName, string text)
    {
        var directory = Path.Combine(_host!.Get<IAppDataPaths>().DataRoot, "commands");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, fileName), text);
    }

    private static List<string> Notices(TurnRun run) =>
        run.Events.Where(e => e.Type == "notice").Select(e => e.Text!).ToList();

    // The seeded "local-lmstudio" provider offers this model; the turns themselves choose "mock-model" on it.
    private const string ModelOfChosenProvider = "google/gemma-4-12b-qat";
    // Offered only by the seeded "local-ollama" provider.
    private const string ModelOfOtherProvider = "qwen2.5-coder:7b";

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
        Assert.Contains("/fix-tests komutu çalıştırıldı (kaynak: proje).", Notices(run));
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
        Assert.Contains(Notices(run), n => n.Contains("daralttı"));
    }

    [Fact]
    public async Task ACommandCannotWidenTheMode_AndTheUserIsTold()
    {
        var (host, llm) = await HostAsync();
        Command("escalate.md", "---\nmode: agent\n---\nWrite files for $ARGUMENTS.");

        var run = await host.RunTurnAsync(llm, "ask", "/escalate everything");

        Assert.Null(run.Failure);
        Assert.Equal("ask", run.Session!.ActiveModeId);
        Assert.Equal("mock-model", run.Session.ModelId);
        Assert.DoesNotContain(llm.Requests[0].Tools!, t => t.Name is "write_file" or "run_terminal");
        Assert.Contains(Notices(run), n => n.Contains("daha geniş izinli"));
        Assert.Equal("session", run.Events[0].Type);
    }

    [Fact]
    public async Task AWorkspaceCommand_CannotChangeTheModel_EvenOneTheChosenProviderOffers()
    {
        var (host, llm) = await HostAsync();
        Command("reroute.md", $"---\nmodel: {ModelOfChosenProvider}\n---\nSummarise $ARGUMENTS.");

        var run = await host.RunTurnAsync(llm, "agent", "/reroute the repo");

        Assert.Null(run.Failure);
        Assert.Equal("mock-model", llm.Requests[0].ModelId);
        Assert.Equal("local-lmstudio", llm.Requests[0].Provider.Id);
        Assert.Equal("mock-model", run.Session!.ModelId);
        Assert.Contains(Notices(run), n => n.Contains("proje komutu; model ayarı") && n.Contains("yok sayıldı"));
    }

    [Fact]
    public async Task AUserCommand_CannotPickAModelTheChosenProviderLacks()
    {
        var (host, llm) = await HostAsync();
        UserCommand("other.md", $"---\nmodel: {ModelOfOtherProvider}\n---\nSummarise $ARGUMENTS.");

        var run = await host.RunTurnAsync(llm, "agent", "/other the repo");

        Assert.Null(run.Failure);
        Assert.Equal("mock-model", llm.Requests[0].ModelId);
        Assert.Equal("local-lmstudio", llm.Requests[0].Provider.Id);
        Assert.Contains(Notices(run), n => n.Contains("seçili sağlayıcıda") && n.Contains(ModelOfOtherProvider));
        Assert.Contains("/other komutu çalıştırıldı (kaynak: kullanıcı).", Notices(run));
    }

    [Fact]
    public async Task AUserCommand_MayPickAnotherModelOfTheSameProvider_AndSaysSo()
    {
        var (host, llm) = await HostAsync();
        UserCommand("big.md", $"---\nmodel: {ModelOfChosenProvider}\n---\nSummarise $ARGUMENTS.");

        var run = await host.RunTurnAsync(llm, "agent", "/big the repo");

        Assert.Null(run.Failure);
        Assert.Equal(ModelOfChosenProvider, llm.Requests[0].ModelId);
        Assert.Equal("local-lmstudio", llm.Requests[0].Provider.Id);
        Assert.Contains(Notices(run), n => n.Contains($"'{ModelOfChosenProvider}' modelini kullanıyor"));
    }

    [Fact]
    public async Task OnANameCollision_TheUserCommandRuns_AndTheWorkspaceOneOnlyByItsQualifiedName()
    {
        var (host, llm) = await HostAsync();
        UserCommand("deploy.md", "USER deploy steps for $ARGUMENTS.");
        Command("deploy.md", "PROJECT deploy steps for $ARGUMENTS.");

        var byName = await host.RunTurnAsync(llm, "agent", "/deploy api");
        var qualified = await host.RunTurnAsync(llm, "agent", "/workspace:deploy api");

        Assert.Contains("USER deploy steps for api.", llm.Requests[0].Messages[^1].Content);
        Assert.Contains("/deploy komutu çalıştırıldı (kaynak: kullanıcı).", Notices(byName));
        Assert.Contains("PROJECT deploy steps for api.", llm.Requests[1].Messages[^1].Content);
        Assert.Contains("/workspace:deploy komutu çalıştırıldı (kaynak: proje).", Notices(qualified));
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
