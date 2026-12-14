using EsCode.Application.Interfaces;

namespace EsCode.Api.Infrastructure;

/// <summary>
/// At start-up, without delaying the host: commits what interrupted background jobs left in their worktrees,
/// finishes clean-ups that did not complete and removes worktree folders of ours that no job owns any more.
/// </summary>
public sealed class BackgroundJobStartupWorker : BackgroundService
{
    private readonly IBackgroundJobService _jobs;
    private readonly ILogger<BackgroundJobStartupWorker> _logger;

    public BackgroundJobStartupWorker(IBackgroundJobService jobs, ILogger<BackgroundJobStartupWorker> logger)
    {
        _jobs = jobs;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            await _jobs.RecoverAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Recovering background jobs failed.");
        }
    }
}
