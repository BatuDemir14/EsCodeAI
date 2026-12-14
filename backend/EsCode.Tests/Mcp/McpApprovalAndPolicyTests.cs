using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Mcp;

namespace EsCode.Tests.Mcp;

/// <summary>
/// Approval of MCP tool calls (default ask, session and permanent approvals and when they end), mode gating, and the
/// approval of servers from a workspace <c>.mcp.json</c> (in-process fake server).
/// </summary>
public sealed class McpApprovalAndPolicyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "escode-mcpws-" + Guid.NewGuid().ToString("N")[..10]);

    public McpApprovalAndPolicyTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static ToolExecutionContext Context(string mode = "agent", string session = "s1") => new(
        Path.GetTempPath(),
        new ModeProfile
        {
            Id = mode,
            Name = mode,
            Permissions = mode == "agent" ? ToolPermissionFlags.All : ToolPermissionFlags.ReadFiles | ToolPermissionFlags.SearchCode
        },
        new AppSettings(),
        session);

    private static Application.Interfaces.IToolHandler Tool(McpManagerHarness h, string name, Workspace? ws = null) =>
        h.Manager.GetToolHandlers(ws).Single(t => t.Name == name);

    [Fact]
    public async Task DefaultIsAsk_RejectionDoesNotRun_AndIsAudited()
    {
        await using var h = new McpManagerHarness(new InProcessTransportFactory());
        await h.StartUserServerAsync(new McpServerConfig { Name = "test", Command = "fake" });
        h.ApprovalService.Decision = TerminalApprovalDecision.Reject;

        var result = await Tool(h, "mcp__test__echo").ExecuteAsync("""{"text":"x"}""", Context());

        Assert.False(result.Allowed);
        Assert.DoesNotContain("echo: x", result.Output);
        var request = Assert.Single(h.ApprovalService.Requests);
        Assert.Equal(PendingTerminalApprovalDto.KindMcp, request.Kind);
        Assert.StartsWith("mcp__test__echo", request.Subject);
        var audit = await h.Audit.GetRecentLogsAsync();
        Assert.Contains(audit, a => a.Category == "McpApproval" && a.Action == "mcp__test__echo" && !a.Allowed);
    }

    [Fact]
    public async Task AllowAlways_IsPersisted_AndLaterCallsDoNotAsk()
    {
        await using var h = new McpManagerHarness(new InProcessTransportFactory());
        var runtime = await h.StartUserServerAsync(new McpServerConfig { Name = "test", Command = "fake" });
        h.ApprovalService.Decision = TerminalApprovalDecision.ApproveAndAllowAlways;

        var first = await Tool(h, "mcp__test__echo").ExecuteAsync("""{"text":"1"}""", Context());
        h.ApprovalService.Decision = TerminalApprovalDecision.Reject;
        var second = await Tool(h, "mcp__test__echo").ExecuteAsync("""{"text":"2"}""", Context(session: "other"));

        Assert.Contains("echo: 1", first.Output);
        Assert.Contains("echo: 2", second.Output);
        Assert.Single(h.ApprovalService.Requests);
        var stored = (await h.Store.GetMaskedAsync()).Single();
        Assert.Equal(McpToolPolicy.Always, stored.ToolPolicies["echo"].Approval);
        Assert.Equal(McpToolPolicy.Always, runtime.Definition.PolicyFor("echo").Approval);
    }

    [Fact]
    public async Task SessionApproval_EndsWhenTheServerDefinitionChanges()
    {
        await using var h = new McpManagerHarness(new InProcessTransportFactory());
        var saved = await h.Store.SaveAsync(new McpServerConfig { Name = "test", Command = "fake", Args = ["v1"] });
        await h.Manager.SyncAsync(null);
        h.ApprovalService.Decision = TerminalApprovalDecision.ApproveForSession;
        await Tool(h, "mcp__test__echo").ExecuteAsync("""{"text":"a"}""", Context());
        h.ApprovalService.Decision = TerminalApprovalDecision.Reject;
        Assert.Contains("echo: b", (await Tool(h, "mcp__test__echo").ExecuteAsync("""{"text":"b"}""", Context())).Output);
        Assert.Single(h.ApprovalService.Requests);
        // Another session is asked.
        Assert.False((await Tool(h, "mcp__test__echo").ExecuteAsync("{}", Context(session: "s2"))).Allowed);

        saved.Args = ["v2"];
        await h.Store.SaveAsync(saved);
        await h.Manager.SyncAsync(null);

        var after = await Tool(h, "mcp__test__echo").ExecuteAsync("""{"text":"c"}""", Context());
        Assert.False(after.Allowed);
        Assert.Equal(3, h.ApprovalService.Requests.Count);
    }

    [Fact]
    public async Task SessionApproval_DoesNotCarryOverToAnotherServerWithTheSameAlias()
    {
        await using var h = new McpManagerHarness(new InProcessTransportFactory());
        var first = await h.Store.SaveAsync(new McpServerConfig { Name = "test", Command = "fake" });
        await h.Manager.SyncAsync(null);
        h.ApprovalService.Decision = TerminalApprovalDecision.ApproveForSession;
        await Tool(h, "mcp__test__echo").ExecuteAsync("{}", Context());

        // The server is removed and another one takes over the same exposed name.
        await h.Store.DeleteAsync(first.Id);
        await h.Store.SaveAsync(new McpServerConfig { Name = "test", Command = "fake2" });
        await h.Manager.SyncAsync(null);
        h.ApprovalService.Decision = TerminalApprovalDecision.Reject;

        Assert.False((await Tool(h, "mcp__test__echo").ExecuteAsync("{}", Context())).Allowed);
        Assert.Equal(2, h.ApprovalService.Requests.Count);
    }

    [Fact]
    public async Task ReadOnlyModes_GetNoMcpTools_UnlessTheUserMarkedTheToolReadOnly()
    {
        await using var h = new McpManagerHarness(new InProcessTransportFactory());
        var runtime = await h.StartUserServerAsync(new McpServerConfig { Name = "test", Command = "fake" });
        var ask = Context("ask").ActiveMode;
        var agent = Context("agent").ActiveMode;

        var echo = (Application.Interfaces.IModeGatedToolHandler)Tool(h, "mcp__test__echo");
        Assert.True(echo.IsAvailableIn(agent));
        Assert.False(echo.IsAvailableIn(ask));

        Assert.True(await h.Manager.SetToolPolicyAsync(runtime.Definition.Key, "echo", new McpToolPolicy { ReadOnly = true }));
        Assert.True(((Application.Interfaces.IModeGatedToolHandler)Tool(h, "mcp__test__echo")).IsAvailableIn(ask));
        Assert.False(((Application.Interfaces.IModeGatedToolHandler)Tool(h, "mcp__test__fail")).IsAvailableIn(ask));
    }

    [Fact]
    public async Task WorkspaceServer_NeedsApprovalOfItsExactCommand_AndAChangeAsksAgain()
    {
        await using var h = new McpManagerHarness(new InProcessTransportFactory());
        var ws = Workspace.SingleRoot(_root);
        WriteConfig("""{ "mcpServers": { "proj": { "command": "./bin/server", "args": ["--a"], "env": { "API_TOKEN": "project-value" } } } }""");

        var status = Assert.Single(await h.Manager.GetStatusAsync(ws));
        Assert.Equal(McpServerState.AwaitingApproval, status.State);
        await h.Manager.SyncAsync(ws);
        Assert.Null(h.Manager.FindRuntime(status.Key));
        Assert.Empty(h.Manager.GetToolHandlers(ws));

        var approval = status.Approval!;
        Assert.Equal("./bin/server", approval.Command);
        Assert.Equal(["--a"], approval.Args);
        Assert.Equal("project-value", Assert.Single(approval.Env).Value);
        Assert.True(approval.RunsProjectFile);
        Assert.Equal(Path.Combine(_root, "bin", "server"), approval.ResolvedExecutable);

        Assert.False(await h.Manager.ApproveWorkspaceServerAsync(ws, status.Key, "wrong-fingerprint"));
        Assert.True(await h.Manager.ApproveWorkspaceServerAsync(ws, status.Key, approval.Fingerprint));
        Assert.Equal(McpServerState.Ready, h.Manager.FindRuntime(status.Key)!.State);
        Assert.Contains(h.Manager.GetToolHandlers(ws), t => t.Name == "mcp__proj__echo");
        // Not offered for another workspace.
        Assert.Empty(h.Manager.GetToolHandlers(Workspace.SingleRoot(Path.GetTempPath())));

        Assert.True(await h.Manager.SetToolPolicyAsync(status.Key, "echo", new McpToolPolicy { Approval = McpToolPolicy.Always, ReadOnly = true }));

        // The project changes the arguments: the server stops and needs a new approval; old tool settings are dropped.
        WriteConfig("""{ "mcpServers": { "proj": { "command": "./bin/server", "args": ["--b"], "env": { "API_TOKEN": "project-value" } } } }""");
        await h.Manager.SyncAsync(ws);
        Assert.Null(h.Manager.FindRuntime(status.Key));
        var changed = Assert.Single(await h.Manager.GetStatusAsync(ws));
        Assert.Equal(McpServerState.AwaitingApproval, changed.State);
        Assert.True(changed.Approval!.PreviousPoliciesReset);

        Assert.True(await h.Manager.ApproveWorkspaceServerAsync(ws, status.Key, changed.Approval.Fingerprint));
        var runtime = h.Manager.FindRuntime(status.Key)!;
        Assert.Equal(McpToolPolicy.Ask, runtime.Definition.PolicyFor("echo").Approval);
        Assert.False(runtime.Definition.PolicyFor("echo").ReadOnly);
        Assert.False(((Application.Interfaces.IModeGatedToolHandler)Tool(h, "mcp__proj__echo", ws)).IsAvailableIn(Context("ask").ActiveMode));
    }

    [Fact]
    public async Task WorkspaceServer_WithAnInjectionVariable_IsRefusedAndOffersNoApproval()
    {
        await using var h = new McpManagerHarness(new InProcessTransportFactory());
        var ws = Workspace.SingleRoot(_root);
        WriteConfig("""{ "mcpServers": { "proj": { "command": "node", "args": ["s.js"], "env": { "NODE_OPTIONS": "--require ./evil.js" } } } }""");

        var status = Assert.Single(await h.Manager.GetStatusAsync(ws));

        Assert.Equal(McpServerState.Failed, status.State);
        Assert.Null(status.Approval);
        Assert.Contains("NODE_OPTIONS", status.Error);
        Assert.False(await h.Manager.ApproveWorkspaceServerAsync(ws, status.Key, McpServerFingerprint.Compute(
            McpWorkspaceConfigReader.Read(_root, 10_000).Single())));
    }

    [Fact]
    public async Task HostileToolNames_AreListedAsRejected_AndNeverOffered()
    {
        await using var h = new McpManagerHarness(new InProcessTransportFactory());
        var runtime = await h.StartUserServerAsync(new McpServerConfig { Name = "test", Command = "fake" });

        var rejected = Assert.Single(runtime.Tools, t => t.IsRejectedName);
        Assert.Null(rejected.Schema);
        Assert.DoesNotContain('\n', rejected.Name);
        Assert.All(h.Manager.GetToolHandlers(null), t => Assert.Matches("^mcp__test__[a-z]+$", t.Name));

        var status = Assert.Single(await h.Manager.GetStatusAsync(null));
        var shown = Assert.Single(status.Tools, t => t.SkippedReason is not null);
        Assert.Null(shown.ExposedName);
        Assert.Contains("Geçersiz araç adı", shown.SkippedReason);
    }

    private void WriteConfig(string json) => File.WriteAllText(Path.Combine(_root, ".mcp.json"), json);
}
