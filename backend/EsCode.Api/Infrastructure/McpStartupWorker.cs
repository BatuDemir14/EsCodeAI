using EsCode.Application.Interfaces;

namespace EsCode.Api.Infrastructure;

/// <summary>Starts the enabled user-level MCP servers when the app starts, without delaying the start of the host.</summary>
public sealed class McpStartupWorker : BackgroundService
{
    private readonly IMcpClientManager _mcp;
    private readonly ILogger<McpStartupWorker> _logger;

    public McpStartupWorker(IMcpClientManager mcp, ILogger<McpStartupWorker> logger)
    {
        _mcp = mcp;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            await _mcp.SyncAsync(null, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Starting the MCP servers failed.");
        }
    }
}
