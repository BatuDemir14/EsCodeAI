using ModelContextProtocol.Client;

namespace EsCode.Infrastructure.Mcp;

/// <summary>A connected transport and what has to be cleaned up with it (the child process of a stdio server).</summary>
internal sealed class McpTransportLease : IAsyncDisposable
{
    private readonly Func<ValueTask>? _cleanup;

    public McpTransportLease(IClientTransport transport, McpStdioProcess? process = null, Func<ValueTask>? cleanup = null)
    {
        Transport = transport;
        Process = process;
        _cleanup = cleanup;
    }

    public IClientTransport Transport { get; }

    public McpStdioProcess? Process { get; }

    /// <summary>Completes when the server process ends; never for servers without a process.</summary>
    public Task Exited => Process?.Exited ?? Task.Delay(Timeout.Infinite);

    public async ValueTask DisposeAsync()
    {
        if (Transport is IAsyncDisposable disposable)
        {
            try
            {
                await disposable.DisposeAsync();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                // Already closed.
            }
        }
        if (Process is not null) await Process.DisposeAsync();
        if (_cleanup is not null) await _cleanup();
    }
}
