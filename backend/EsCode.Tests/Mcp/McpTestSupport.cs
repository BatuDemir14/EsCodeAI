using System.Diagnostics;
using System.IO.Pipelines;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Mcp;
using EsCode.Infrastructure.Persistence;
using EsCode.Tests.McpFakeServer;
using EsCode.Tests.Persistence;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace EsCode.Tests.Mcp;

/// <summary>Helpers for the MCP client tests: the fake server as a child process or in-process, and a manager over a temp database.</summary>
internal static class McpTestSupport
{
    /// <summary>Short timeouts so failure paths finish quickly; the product defaults are 20 s / 60 s.</summary>
    public static McpRuntimeOptions FastOptions(TimeSpan? callTimeout = null) => new()
    {
        StartTimeout = TimeSpan.FromSeconds(15),
        CallTimeout = callTimeout ?? TimeSpan.FromSeconds(15),
        RestartBackoff = TimeSpan.FromMilliseconds(50)
    };

    /// <summary>The dotnet host that runs this test process (found from the runtime directory, not from PATH).</summary>
    public static string DotnetHost()
    {
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var root = Path.GetFullPath(Path.Combine(runtimeDir, "..", "..", ".."));
        var exe = Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        return File.Exists(exe) ? exe : "dotnet";
    }

    public static string FakeServerDll => typeof(FakeMcpServer).Assembly.Location;

    /// <summary>A user-level stdio server that runs the fake MCP server.</summary>
    public static McpServerConfig StdioServer(string name, params string[] extraArgs) => new()
    {
        Name = name,
        Transport = McpServerConfig.TransportStdio,
        Command = DotnetHost(),
        Args = [FakeServerDll, .. extraArgs]
    };

    public static McpServerDefinition Definition(string name, params string[] extraArgs) => new()
    {
        Key = "k-" + name,
        Name = name,
        Source = McpServerDefinition.SourceUser,
        Transport = McpServerConfig.TransportStdio,
        Command = DotnetHost(),
        Args = [FakeServerDll, .. extraArgs]
    };

    public static async Task Eventually(Func<bool> condition, TimeSpan? timeout = null, string? because = null)
    {
        var limit = Stopwatch.StartNew();
        while (!condition())
        {
            if (limit.Elapsed > (timeout ?? TimeSpan.FromSeconds(20)))
                Assert.Fail("Condition not met in time" + (because is null ? "." : ": " + because));
            await Task.Delay(20);
        }
    }

    public static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static void KillIfRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Not running.
        }
    }

    public static string TextOf(CallToolResult result) =>
        string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));
}

/// <summary>Runs the fake server in this process over in-memory pipes (no child process).</summary>
internal sealed class InProcessTransportFactory : IMcpTransportFactory
{
    public int Connections;

    public Task<McpTransportLease> ConnectAsync(McpServerDefinition definition, string workingDirectory, McpLogBuffer log, CancellationToken ct)
    {
        Interlocked.Increment(ref Connections);
        var toServer = new Pipe();
        var toClient = new Pipe();
        var server = McpServer.Create(
            new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream(), definition.Name),
            FakeMcpServer.CreateOptions());
        var run = server.RunAsync(CancellationToken.None);
        var transport = new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream());
        return Task.FromResult(new McpTransportLease(transport, cleanup: async () =>
        {
            await server.DisposeAsync();
            try { await run; } catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
        }));
    }
}

/// <summary>Approval service that answers every request with a fixed decision and records the requests.</summary>
internal sealed class FixedApprovalService : ITerminalApprovalService
{
    public TerminalApprovalDecision Decision { get; set; } = TerminalApprovalDecision.Reject;
    public List<(string Kind, string Subject, string Detail)> Requests { get; } = [];

    public bool RequiresApproval(string commandLine, AppSettings settings) => true;

    public IDisposable RegisterSessionListener(string sessionId, Action<PendingTerminalApprovalDto> onApprovalRequested) =>
        new NoopDisposable();

    public Task<TerminalApprovalDecision> RequestApprovalAsync(string? sessionId, string workingDirectory, string commandLine, string reason, CancellationToken ct = default) =>
        RequestApprovalAsync(sessionId, PendingTerminalApprovalDto.KindTerminal, commandLine, workingDirectory, reason, ct);

    public Task<TerminalApprovalDecision> RequestApprovalAsync(string? sessionId, string kind, string subject, string detail, string reason, CancellationToken ct = default)
    {
        lock (Requests) Requests.Add((kind, subject, detail));
        return Task.FromResult(Decision);
    }

    public bool ResolveApproval(string approvalId, TerminalApprovalDecision decision) => false;

    private sealed class NoopDisposable : IDisposable
    {
        public void Dispose() { }
    }
}

/// <summary>A manager over a temp database and data directory, with a chosen transport factory.</summary>
internal sealed class McpManagerHarness : IAsyncDisposable
{
    private readonly TempDatabase _temp = new();
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "escode-mcp-test-" + Guid.NewGuid().ToString("N")[..10]);

    public McpManagerHarness(IMcpTransportFactory? factory = null, McpRuntimeOptions? options = null, Application.Services.Permissions.AutoModeApprover? auto = null)
    {
        Directory.CreateDirectory(_dataDir);
        Db = _temp.CreateInitialized();
        Options = options ?? McpTestSupport.FastOptions();
        Store = new McpUserServerStore(new CustomizationRepository(Db), _temp.CreateProtector());
        Approvals = new McpWorkspaceApprovalRepository(Db);
        Audit = new AuditLogRepository(Db);
        Manager = new McpClientManager(
            Store,
            Approvals,
            factory ?? new McpTransportFactory(Options),
            Options,
            new AppDataPaths(_dataDir, isOverridden: true),
            new McpApprovalGate(ApprovalService, auto),
            Audit);
    }

    public SqliteConnectionFactory Db { get; }
    public McpRuntimeOptions Options { get; }
    public McpUserServerStore Store { get; }
    public McpWorkspaceApprovalRepository Approvals { get; }
    public AuditLogRepository Audit { get; }
    public FixedApprovalService ApprovalService { get; } = new();
    public McpClientManager Manager { get; }

    public async Task<McpServerRuntime> StartUserServerAsync(McpServerConfig config)
    {
        var saved = await Store.SaveAsync(config);
        await Manager.SyncAsync(null);
        return Manager.FindRuntime(saved.Id) ?? throw new InvalidOperationException("no runtime");
    }

    public async ValueTask DisposeAsync()
    {
        await Manager.DisposeAsync();
        _temp.Dispose();
        EsCode.Tests.Checkpoints.CheckpointTestSupport.DeleteDirectory(_dataDir);
    }
}
