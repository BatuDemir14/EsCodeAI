using System.Diagnostics;
using System.Globalization;

namespace EsCode.Api.Infrastructure;

/// <summary>
/// Stops the backend when the desktop app that started it is gone. The app passes its process id in
/// <see cref="EnvironmentVariable"/>; if that process exits without stopping us (crash, force quit), the host shuts
/// down normally, which also stops the language servers and MCP servers it started. Without the variable this does
/// nothing (a backend started by hand or by a launcher script).
/// </summary>
public sealed class ParentProcessWatcher : BackgroundService
{
    public const string EnvironmentVariable = "ESCODE_PARENT_PID";

    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(2);

    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<ParentProcessWatcher> _logger;
    private readonly int? _parentPid;
    private readonly Func<int, bool> _isAlive;
    private readonly TimeSpan _pollInterval;

    public ParentProcessWatcher(IHostApplicationLifetime lifetime, ILogger<ParentProcessWatcher> logger)
        : this(lifetime, logger, ParsePid(Environment.GetEnvironmentVariable(EnvironmentVariable)), IsProcessAlive, DefaultPollInterval)
    {
    }

    /// <summary>For tests: a given parent, liveness check and poll interval.</summary>
    public ParentProcessWatcher(
        IHostApplicationLifetime lifetime,
        ILogger<ParentProcessWatcher> logger,
        int? parentPid,
        Func<int, bool> isAlive,
        TimeSpan pollInterval)
    {
        _lifetime = lifetime;
        _logger = logger;
        _parentPid = parentPid;
        _isAlive = isAlive;
        _pollInterval = pollInterval;
    }

    /// <summary>A positive process id, or null for a missing or malformed value.</summary>
    public static int? ParsePid(string? value)
        => int.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var pid) && pid > 0 ? pid : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_parentPid is not { } pid) return;

        using var timer = new PeriodicTimer(_pollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (_isAlive(pid)) continue;
                _logger.LogWarning("The desktop app (process {Pid}) exited; stopping the backend.", pid);
                _lifetime.StopApplication();
                return;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is stopping.
        }
    }

    private static bool IsProcessAlive(int pid)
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
}
