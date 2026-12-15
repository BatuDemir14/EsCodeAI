using EsCode.Application.Models;
using EsCode.Infrastructure.Mcp;

namespace EsCode.Tests.Mcp;

/// <summary>
/// The MCP client against the fake server started as a real child process (stdio): start, discovery, calls,
/// failures, the start timeout, the one automatic restart and process cleanup.
/// </summary>
public sealed class McpStdioClientTests
{
    [Fact]
    public async Task Start_ListsTools_CallsEchoAndFail_ThenStopKillsTheProcess()
    {
        await using var h = new McpManagerHarness();
        var runtime = await h.StartUserServerAsync(McpTestSupport.StdioServer("test"));

        Assert.Equal(McpServerState.Ready, runtime.State);
        Assert.Contains(runtime.Tools, t => t.Name == "echo" && t.Schema is not null);
        Assert.Contains(runtime.Tools, t => t.Name == "fail");
        var pid = runtime.ProcessId!.Value;
        Assert.True(McpTestSupport.IsRunning(pid));

        var echo = await runtime.CallAsync("echo", new() { ["text"] = "hallo" }, CancellationToken.None);
        Assert.Equal("echo: hallo", McpTestSupport.TextOf(echo));
        Assert.NotEqual(true, echo.IsError);

        var fail = await runtime.CallAsync("fail", [], CancellationToken.None);
        Assert.True(fail.IsError);

        var names = h.Manager.GetToolHandlers(null).Select(t => t.Name).ToList();
        Assert.Contains("mcp__test__echo", names);
        Assert.Contains("mcp__test__fail", names);
        Assert.Contains(h.Manager.GetLog(runtime.Definition.Key), l => l.Contains("fake server: started"));

        await h.Manager.StopAsync(runtime.Definition.Key);
        Assert.False(McpTestSupport.IsRunning(pid));
        Assert.Empty(h.Manager.GetToolHandlers(null));
    }

    [Fact]
    public async Task MissingCommand_IsFailedWithReason()
    {
        await using var h = new McpManagerHarness();
        var config = McpTestSupport.StdioServer("ghost");
        config.Command = Path.Combine(Path.GetTempPath(), "escode-no-such-command-" + Guid.NewGuid().ToString("N"));
        config.Args = [];
        var runtime = await h.StartUserServerAsync(config);

        Assert.Equal(McpServerState.Failed, runtime.State);
        Assert.Contains("çalıştırılamadı", runtime.Error);
        var status = Assert.Single(await h.Manager.GetStatusAsync(null));
        Assert.Equal(McpServerState.Failed, status.State);
        Assert.False(string.IsNullOrWhiteSpace(status.Error));
    }

    [Fact]
    public async Task ServerThatNeverAnswers_FailsWithStartTimeout_AndIsKilled()
    {
        var options = new McpRuntimeOptions { StartTimeout = TimeSpan.FromSeconds(2), RestartBackoff = TimeSpan.Zero };
        await using var h = new McpManagerHarness(options: options);
        var runtime = await h.StartUserServerAsync(McpTestSupport.StdioServer("mute", "--hang"));

        Assert.Equal(McpServerState.Failed, runtime.State);
        Assert.Contains("zaman aşımı", runtime.Error);
        Assert.Null(runtime.ProcessId);
    }

    [Fact]
    public async Task ServerThatExitsAtStart_IsFailed_WithItsStderrInTheLog()
    {
        await using var h = new McpManagerHarness();
        var runtime = await h.StartUserServerAsync(McpTestSupport.StdioServer("quitter", "--exit"));

        Assert.Equal(McpServerState.Failed, runtime.State);
        await McpTestSupport.Eventually(() => h.Manager.GetLog(runtime.Definition.Key).Any(l => l.Contains("exiting on purpose")));
    }

    [Fact]
    public async Task CrashedServer_IsRestartedOnce_ThenStaysFailed()
    {
        await using var h = new McpManagerHarness();
        var runtime = await h.StartUserServerAsync(McpTestSupport.StdioServer("crashy"));
        var firstPid = runtime.ProcessId!.Value;

        await Assert.ThrowsAnyAsync<Exception>(() => runtime.CallAsync("crash", [], CancellationToken.None));
        await McpTestSupport.Eventually(() => runtime.State == McpServerState.Ready && runtime.ProcessId is { } p && p != firstPid,
            because: "the crashed server is restarted once");
        Assert.Equal(1, runtime.RestartCount);
        Assert.False(McpTestSupport.IsRunning(firstPid));

        var echo = await runtime.CallAsync("echo", new() { ["text"] = "again" }, CancellationToken.None);
        Assert.Equal("echo: again", McpTestSupport.TextOf(echo));

        await Assert.ThrowsAnyAsync<Exception>(() => runtime.CallAsync("crash", [], CancellationToken.None));
        await McpTestSupport.Eventually(() => runtime.State == McpServerState.Failed, because: "the second crash is not restarted");
        Assert.Contains("kapandı", runtime.Error);
        Assert.Equal(1, runtime.RestartCount);

        // A manual restart resets the budget.
        Assert.True(await h.Manager.RestartAsync(runtime.Definition.Key, null));
        Assert.Equal(McpServerState.Ready, runtime.State);
        Assert.Equal(0, runtime.RestartCount);
    }

    [Fact]
    public async Task Dispose_KillsTheWholeProcessTree_NoOrphans()
    {
        int serverPid;
        int grandchildPid;
        var h = new McpManagerHarness();
        try
        {
            var runtime = await h.StartUserServerAsync(McpTestSupport.StdioServer("tree"));
            serverPid = runtime.ProcessId!.Value;
            var spawned = await runtime.CallAsync("spawn", [], CancellationToken.None);
            grandchildPid = int.Parse(McpTestSupport.TextOf(spawned), System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(McpTestSupport.IsRunning(grandchildPid));
        }
        finally
        {
            await h.DisposeAsync();
        }

        try
        {
            await McpTestSupport.Eventually(() => !McpTestSupport.IsRunning(serverPid), because: "server process killed");
            await McpTestSupport.Eventually(() => !McpTestSupport.IsRunning(grandchildPid), because: "grandchild killed with the tree");
        }
        finally
        {
            McpTestSupport.KillIfRunning(grandchildPid);
        }
    }

    [Fact]
    public async Task CallTimeout_CancelsTheCallOnTheServer()
    {
        await using var h = new McpManagerHarness(options: McpTestSupport.FastOptions(callTimeout: TimeSpan.FromMilliseconds(500)));
        var runtime = await h.StartUserServerAsync(McpTestSupport.StdioServer("slowpoke"));

        var error = await Assert.ThrowsAsync<TimeoutException>(() => runtime.CallAsync("slow", [], CancellationToken.None));
        Assert.Contains("yanıt vermedi", error.Message);
        // The SDK sent notifications/cancelled: the server saw its request token cancelled.
        await McpTestSupport.Eventually(() => h.Manager.GetLog(runtime.Definition.Key).Any(l => l.Contains("slow: cancelled")));
        Assert.Equal(McpServerState.Ready, runtime.State);
    }

    [Fact]
    public async Task ToolHandler_TurnsServerErrorsIntoAFailedToolResult()
    {
        await using var h = new McpManagerHarness();
        h.ApprovalService.Decision = TerminalApprovalDecision.ApproveOnce;
        await h.StartUserServerAsync(McpTestSupport.StdioServer("test"));
        var fail = h.Manager.GetToolHandlers(null).Single(t => t.Name == "mcp__test__fail");

        var result = await fail.ExecuteAsync("{}", new ToolExecutionContext(Path.GetTempPath(), new Domain.Entities.ModeProfile(), new Domain.Entities.AppSettings(), "s1"));

        Assert.True(result.Allowed);
        Assert.False(result.Success);
        Assert.Contains("the fail tool failed", result.Output);
        Assert.Contains("<mcp_tool_result>", result.Output);
    }
}
