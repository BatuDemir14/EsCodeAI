using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Tests.Workspaces;

namespace EsCode.Tests.Agent;

/// <summary>A whole agent turn, driven by a scripted LLM, over a workspace with two roots.</summary>
public sealed class MultiRootAgentTurnTests : IDisposable
{
    private readonly AgentTestHost _host = new(useScriptedVerifier: true);
    private readonly TwoRootWorkspace _folders = new();

    public void Dispose()
    {
        _host.Dispose();
        _folders.Dispose();
    }

    private async Task<Workspace> CreateWorkspaceAsync() =>
        await _host.Get<IWorkspaceRepository>().CreateAsync("shop", [_folders.ApiPath, _folders.MobilPath]);

    private Task<List<AgentStreamEvent>> RunTurnAsync(string sessionId, string? workspaceId, string? workspacePath = null) =>
        AgentTestHost.CollectAsync(_host.Get<IAgentOrchestrator>().RunChatTurnAsync(new ChatTurnRequest(
            sessionId, "Rename the order endpoint in both projects", "agent", "local-lmstudio", "mock-model",
            workspacePath, WorkspaceId: workspaceId)));

    [Fact]
    public async Task AgentEditsAFileInEachRoot_AndEveryDiffCarriesItsOwnRoot()
    {
        _folders.Write(_folders.ApiPath, "src/a.cs", "class A { string Route = \"/orders\"; }");
        _folders.Write(_folders.MobilPath, "App.tsx", "export const url = '/orders';");
        var workspace = await CreateWorkspaceAsync();

        _host.Llm.EnqueueToolCalls(("read_file", """{"path":"api:src/a.cs"}"""));
        _host.Llm.EnqueueToolCalls(
            ("edit_file", """{"path":"api:src/a.cs","target":"/orders","replacement":"/v2/orders"}"""),
            ("edit_file", """{"path":"mobil:App.tsx","target":"'/orders'","replacement":"'/v2/orders'"}"""));
        _host.Llm.EnqueueText("Updated the route in the api project and the url in the mobil project to /v2/orders.");

        var events = await RunTurnAsync("multi-root-turn", workspace.Id);

        Assert.DoesNotContain(events, e => e.Type == "error");
        Assert.Equal(
            new[] { "read_file:True", "edit_file:True", "edit_file:True" },
            events.Where(e => e.Type == "tool_result" && e.Tool!.ToolName != "verify_changes")
                .Select(e => $"{e.Tool!.ToolName}:{e.Tool.Success}").ToArray());

        // Files changed in the right folders, and only there.
        Assert.Contains("/v2/orders", File.ReadAllText(Path.Combine(_folders.ApiPath, "src", "a.cs")));
        Assert.Equal("export const url = '/v2/orders';", File.ReadAllText(Path.Combine(_folders.MobilPath, "App.tsx")));
        Assert.False(File.Exists(Path.Combine(_folders.ApiPath, "App.tsx")));
        Assert.False(File.Exists(Path.Combine(_folders.MobilPath, "src", "a.cs")));

        // The stream announced one diff per file, each with its root.
        var streamed = events.Where(e => e.Type == "diff_created").Select(e => e.Diff!).ToList();
        Assert.Equal(new[] { "api:src/a.cs", "mobil:App.tsx" }, streamed.Select(d => $"{d.RootName}:{d.RelativePath}").ToArray());

        // And the stored diff records agree.
        var stored = await _host.Get<IDiffReviewService>().GetDiffsAsync(status: DiffReviewStatus.Pending);
        var apiDiff = Assert.Single(stored, d => d.RelativePath == "src/a.cs");
        var mobilDiff = Assert.Single(stored, d => d.RelativePath == "App.tsx");
        Assert.Equal(("api", workspace.Roots[0].Id, _folders.ApiPath), (apiDiff.RootName, apiDiff.RootId, apiDiff.WorkspacePath));
        Assert.Equal(("mobil", workspace.Roots[1].Id, _folders.MobilPath), (mobilDiff.RootName, mobilDiff.RootId, mobilDiff.WorkspacePath));
        Assert.All(stored, d => Assert.Equal(workspace.Id, d.WorkspaceId));
        Assert.All(stored, d => Assert.Equal("multi-root-turn", d.SessionId));
        Assert.Contains("\"/orders\"", apiDiff.OriginalContent);
        Assert.Contains("/v2/orders", apiDiff.ProposedContent);
        Assert.Equal("export const url = '/orders';", mobilDiff.OriginalContent);

        // Each root is listed per root path, so the per-folder views used by the UI stay correct.
        Assert.Single(await _host.Get<IDiffReviewService>().GetDiffsAsync(_folders.ApiPath, DiffReviewStatus.Pending));
        Assert.Single(await _host.Get<IDiffReviewService>().GetDiffsAsync(_folders.MobilPath, DiffReviewStatus.Pending));

        // Each project was verified in its own folder.
        Assert.Equal(2, _host.Verifier.Calls);

        var session = await _host.Get<IChatRepository>().GetSessionAsync("multi-root-turn");
        Assert.Equal(workspace.Id, session!.WorkspaceId);
        Assert.Equal(_folders.ApiPath, session.WorkspacePath);
    }

    [Fact]
    public async Task SystemPrompt_ListsTheOpenRoots_AndTheAddressingRule()
    {
        var workspace = await CreateWorkspaceAsync();
        _host.Llm.EnqueueText("Nothing to change here; both projects already use the new endpoint path.");

        await RunTurnAsync("multi-root-prompt", workspace.Id);

        var system = _host.Llm.Requests[0].Messages.First(m => m.Role == "system").Content;
        Assert.Contains("## Workspace Roots", system);
        Assert.Contains($"- api: {_folders.ApiPath}", system);
        Assert.Contains($"- mobil: {_folders.MobilPath}", system);
        Assert.Contains("rootName:relative/path", system);
        Assert.Contains("api:src/app.cs", system);
    }

    [Fact]
    public async Task SystemPrompt_LoadsTheProjectRuleFilesOfEveryRoot()
    {
        _folders.Write(_folders.ApiPath, "AGENTS.md", "API-RULE: controllers stay thin.");
        _folders.Write(_folders.MobilPath, "AGENTS.md", "MOBIL-RULE: no inline styles.");
        var workspace = await CreateWorkspaceAsync();
        _host.Llm.EnqueueText("Both projects already follow their own rule files, so there is nothing to change.");

        await RunTurnAsync("multi-root-rules", workspace.Id);

        var system = _host.Llm.Requests[0].Messages.First(m => m.Role == "system").Content;
        Assert.Contains("API-RULE: controllers stay thin.", system);
        Assert.Contains("MOBIL-RULE: no inline styles.", system);
        Assert.Contains("root=\"api\"", system);
        Assert.Contains("root=\"mobil\"", system);
    }

    [Fact]
    public async Task EscapeAttemptDuringATurn_IsBlocked_AndTheModelIsTold()
    {
        var workspace = await CreateWorkspaceAsync();
        _host.Llm.EnqueueToolCalls(("write_file", """{"path":"api:../../escaped.txt","content":"x"}"""));
        _host.Llm.EnqueueText("I could not write outside the workspace roots, so nothing was changed.");

        var events = await RunTurnAsync("multi-root-escape", workspace.Id);

        var result = Assert.Single(events, e => e.Type == "tool_result" && e.Tool!.ToolName == "write_file").Tool!;
        Assert.False(result.Success);
        Assert.Contains("Security Violation", result.ResultContent);
        Assert.DoesNotContain(events, e => e.Type == "diff_created");
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_folders.BaseDir)!, "escaped.txt")));
        Assert.False(File.Exists(Path.Combine(_folders.BaseDir, "escaped.txt")));
    }

    [Fact]
    public async Task UnknownWorkspaceId_FailsTheTurnWithAnError()
    {
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => RunTurnAsync("multi-root-missing", "no-such-workspace"));
        Assert.Contains("no-such-workspace", ex.Message);
    }

    [Fact]
    public async Task PathOnlyRequest_StillWorks_AndBindsTheSessionToASingleRootWorkspace()
    {
        _host.Llm.EnqueueToolCalls(("write_file", """{"path":"notes.md","content":"hello"}"""));
        _host.Llm.EnqueueText("Created notes.md in the project folder with the greeting text.");

        var events = await RunTurnAsync("legacy-turn", workspaceId: null, workspacePath: _host.Workspace);

        Assert.DoesNotContain(events, e => e.Type == "error");
        Assert.Equal("hello", _host.ReadFile("notes.md"));
        var system = _host.Llm.Requests[0].Messages.First(m => m.Role == "system").Content;
        Assert.DoesNotContain("## Workspace Roots", system);
        Assert.Contains($"Active Workspace Root: {_host.Workspace}", system);

        var session = await _host.Get<IChatRepository>().GetSessionAsync("legacy-turn");
        Assert.Equal(_host.Workspace, session!.WorkspacePath);
        var workspace = await _host.Get<IWorkspaceRepository>().GetAsync(session.WorkspaceId!);
        Assert.Equal(Path.GetFullPath(_host.Workspace), Assert.Single(workspace!.Roots).Path);

        // A second turn in the same folder reuses that workspace instead of creating another.
        _host.Llm.EnqueueText("Nothing else to do; the note file already contains the greeting text.");
        await RunTurnAsync("legacy-turn-2", workspaceId: null, workspacePath: _host.Workspace);
        Assert.Single(await _host.Get<IWorkspaceRepository>().GetAllAsync());
    }
}
