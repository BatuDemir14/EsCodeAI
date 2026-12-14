namespace EsCode.Infrastructure.LanguageServers;

/// <summary>Configuration of the language-server manager (tests replace the server commands).</summary>
public sealed class LanguageServerOptions
{
    public bool Enabled { get; init; } = true;

    public IReadOnlyList<LanguageServerDefinition> Servers { get; init; } = LanguageServerCatalog.Defaults;

    /// <summary>A server with no request for this long is shut down (issue #17: 10 minutes).</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>How often idle servers are looked for.</summary>
    public TimeSpan IdleCheckInterval { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>Longest wait for the answer to <c>initialize</c>.</summary>
    public TimeSpan InitializeTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Delay before the one restart of a crashed server.</summary>
    public TimeSpan RestartDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>A crashed server is restarted this many times, then marked failed (issue #17: once).</summary>
    public int MaxRestarts { get; init; } = 1;

    /// <summary>Longest wait for a graceful <c>shutdown</c>/<c>exit</c> before the process tree is killed.</summary>
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Files kept open per server; the least recently used one is closed beyond this.</summary>
    public int MaxOpenDocuments { get; init; } = 200;

    /// <summary>Larger files are not sent to a server.</summary>
    public long MaxFileBytes { get; init; } = 2 * 1024 * 1024;

    /// <summary>Extra folders searched for server executables besides PATH (null: the well-known tool folders).</summary>
    public IReadOnlyList<string>? ExtraSearchDirectories { get; init; }

    public static LanguageServerOptions Disabled { get; } = new() { Enabled = false, Servers = [] };
}
