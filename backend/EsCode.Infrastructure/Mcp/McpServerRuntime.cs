using EsCode.Application.Models;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// One server's connection: start (process or HTTP session, <c>initialize</c>, <c>tools/list</c>) within the start
/// timeout, tool calls within the call timeout (cancellation is sent to the server as <c>notifications/cancelled</c> by
/// the SDK), one automatic restart after a crash (bounded by <see cref="McpRuntimeOptions.MaxAutoRestarts"/>) and a
/// stop that kills the process tree.
/// </summary>
internal sealed class McpServerRuntime : IAsyncDisposable
{
    private readonly IMcpTransportFactory _factory;
    private readonly McpRuntimeOptions _options;
    private readonly string _workingDirectory;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly object _sync = new();
    private McpClient? _client;
    private McpTransportLease? _lease;
    private int _generation;
    private bool _disposed;

    public McpServerRuntime(McpServerDefinition definition, IMcpTransportFactory factory, McpRuntimeOptions options, string workingDirectory)
    {
        Definition = definition;
        _factory = factory;
        _options = options;
        _workingDirectory = workingDirectory;
        Log = new McpLogBuffer(options.MaxLogLines);
        Log.SetSecrets(definition.SecretValues);
    }

    public McpServerDefinition Definition { get; private set; }
    public McpServerState State { get; private set; } = McpServerState.Stopped;
    public string? Error { get; private set; }
    public IReadOnlyList<McpDiscoveredTool> Tools { get; private set; } = [];
    public int RestartCount { get; private set; }
    public McpLogBuffer Log { get; }

    /// <summary>Process id of a running stdio server (tests check that it is gone after a stop).</summary>
    public int? ProcessId => _lease?.Process?.ProcessId;

    /// <summary>Raised after every state change.</summary>
    public event Action<McpServerRuntime>? Changed;

    /// <summary>Replaces the definition without a restart (tool policies changed, nothing that decides what runs).</summary>
    public void UpdatePolicies(McpServerDefinition definition) => Definition = definition;

    /// <summary>Stops a running instance and starts with <paramref name="definition"/>; a manual start resets the restart count.</summary>
    public async Task StartAsync(McpServerDefinition definition, bool resetRestarts, CancellationToken ct = default)
    {
        await _lifecycle.WaitAsync(ct);
        try
        {
            if (_disposed) return;
            await StopCoreAsync();
            Definition = definition;
            Log.SetSecrets(definition.SecretValues);
            if (resetRestarts) RestartCount = 0;
            await StartCoreAsync(ct);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycle.WaitAsync();
        try
        {
            await StopCoreAsync();
            SetState(McpServerState.Stopped, null);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async Task<CallToolResult> CallAsync(string toolName, Dictionary<string, object?> arguments, CancellationToken ct)
    {
        var client = _client;
        if (State != McpServerState.Ready || client is null)
            throw new McpException($"MCP sunucusu '{Definition.Name}' hazır değil ({State}).");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.CallTimeout);
        try
        {
            return await client.CallToolAsync(toolName, arguments, cancellationToken: timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"MCP aracı '{toolName}' {_options.CallTimeout.TotalSeconds:0} sn içinde yanıt vermedi.");
        }
    }

    private async Task StartCoreAsync(CancellationToken ct)
    {
        if (Definition.ConfigError is { } configError)
        {
            SetState(McpServerState.Failed, configError);
            return;
        }

        SetState(McpServerState.Starting, null);
        var generation = Interlocked.Increment(ref _generation);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.StartTimeout);
        McpTransportLease? lease = null;
        McpClient? client = null;
        try
        {
            lease = await _factory.ConnectAsync(Definition, _workingDirectory, Log, timeout.Token);
            _lease = lease;
            client = await McpClient.CreateAsync(
                lease.Transport,
                new McpClientOptions
                {
                    ClientInfo = new Implementation { Name = "EsCode", Version = "1.0" },
                    InitializationTimeout = _options.StartTimeout
                },
                loggerFactory: null,
                cancellationToken: timeout.Token).WaitAsync(timeout.Token);

            var listed = await client.ListToolsAsync(cancellationToken: timeout.Token).AsTask().WaitAsync(timeout.Token);
            var tools = listed
                .OrderBy(t => t.Name, StringComparer.Ordinal)
                .Select((t, i) => i < _options.MaxToolsPerServer
                    ? McpToolSchemaSanitizer.Sanitize(Definition.Name, t.ProtocolTool, _options)
                    : new McpDiscoveredTool(McpToolSchemaSanitizer.Clean(t.Name, 128), string.Empty, null, $"Sunucu başına en fazla {_options.MaxToolsPerServer} araç."))
                .ToList();

            lock (_sync)
            {
                _client = client;
                Tools = tools;
            }
            SetState(McpServerState.Ready, null);
            _ = WatchAsync(client, lease, generation);
        }
        catch (Exception ex)
        {
            lease?.Process?.Kill();
            if (client is not null) await DisposeQuietlyAsync(client);
            if (lease is not null) await lease.DisposeAsync();
            _lease = null;
            var message = ex is OperationCanceledException && !ct.IsCancellationRequested
                ? $"Başlatma zaman aşımı ({_options.StartTimeout.TotalSeconds:0} sn): sunucu initialize/tools/list isteğine yanıt vermedi."
                : Describe(ex);
            SetState(McpServerState.Failed, message);
            if (ct.IsCancellationRequested) throw;
        }
    }

    private async Task WatchAsync(McpClient client, McpTransportLease lease, int generation)
    {
        await Task.WhenAny(client.Completion, lease.Exited);
        if (generation != Volatile.Read(ref _generation) || _disposed) return;

        var exit = lease.Exited.IsCompleted && lease.Process is { } p ? $" (çıkış kodu {await p.Exited})" : string.Empty;
        await _lifecycle.WaitAsync();
        try
        {
            if (generation != _generation || _disposed) return;
            await StopCoreAsync();
            generation = Volatile.Read(ref _generation);
            if (RestartCount >= _options.MaxAutoRestarts)
            {
                SetState(McpServerState.Failed, $"Sunucu beklenmedik şekilde kapandı{exit}; otomatik yeniden başlatma hakkı kullanıldı.");
                return;
            }
            RestartCount++;
            SetState(McpServerState.Starting, $"Sunucu kapandı{exit}; yeniden başlatılıyor.");
        }
        finally
        {
            _lifecycle.Release();
        }

        await Task.Delay(_options.RestartBackoff);
        await _lifecycle.WaitAsync();
        try
        {
            // A manual start or stop during the wait wins.
            if (_disposed || generation != _generation) return;
            await StartCoreAsync(CancellationToken.None);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        Interlocked.Increment(ref _generation);
        McpClient? client;
        McpTransportLease? lease;
        lock (_sync)
        {
            client = _client;
            lease = _lease;
            _client = null;
            _lease = null;
            Tools = [];
        }
        // The process tree goes first, so disposing the client cannot let the server exit and orphan its children.
        lease?.Process?.Kill();
        if (client is not null) await DisposeQuietlyAsync(client);
        if (lease is not null) await lease.DisposeAsync();
    }

    private static async Task DisposeQuietlyAsync(McpClient client)
    {
        try
        {
            await client.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException or TimeoutException or McpException)
        {
            // The connection is gone either way.
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        McpStartException => ex.Message,
        HttpRequestException http => $"HTTP hatası: {http.Message}",
        McpException mcp => $"MCP hatası: {mcp.Message}",
        IOException io => $"Bağlantı kesildi: {io.Message}",
        _ => $"{ex.GetType().Name}: {ex.Message}"
    };

    private void SetState(McpServerState state, string? error)
    {
        State = state;
        Error = error;
        Changed?.Invoke(this);
    }

    public async ValueTask DisposeAsync()
    {
        await _lifecycle.WaitAsync();
        try
        {
            _disposed = true;
            await StopCoreAsync();
            State = McpServerState.Stopped;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Kills the process at once (app exit); no protocol shutdown.</summary>
    public void KillNow() => _lease?.Process?.Kill();
}
