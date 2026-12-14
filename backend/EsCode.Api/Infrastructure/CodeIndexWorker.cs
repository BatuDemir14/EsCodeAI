using EsCode.Application.Interfaces;

namespace EsCode.Api.Infrastructure;

/// <summary>
/// Runs code indexing in the background for the lifetime of the host: first an incremental refresh of every
/// index that already exists (files changed while the app was closed), then the queue. Stops with the host.
/// </summary>
public sealed class CodeIndexWorker : BackgroundService
{
    private readonly ICodeIndexService _index;
    private readonly IWorkspaceRepository _workspaces;
    private readonly ILogger<CodeIndexWorker> _logger;

    public CodeIndexWorker(ICodeIndexService index, IWorkspaceRepository workspaces, ILogger<CodeIndexWorker> logger)
    {
        _index = index;
        _workspaces = workspaces;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Yield first, so a slow start of this worker never delays the start of the host.
        await Task.Yield();
        try
        {
            await QueueRefreshOfExistingIndexesAsync(stoppingToken);
            await _index.RunQueueAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task QueueRefreshOfExistingIndexesAsync(CancellationToken ct)
    {
        try
        {
            var roots = (await _workspaces.GetAllAsync(ct))
                .SelectMany(w => w.Roots)
                .Select(r => r.Path)
                .Distinct(StringComparer.Ordinal);
            foreach (var root in roots)
            {
                if (_index.HasIndex(root)) _index.RequestBuild(root, force: false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Code index: could not queue the startup refresh; indexes are refreshed on the next build.");
        }
    }
}
