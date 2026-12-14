using EsCode.Application.Interfaces;

namespace EsCode.Application.Services;

public sealed class SessionTurnTracker : ISessionTurnTracker
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private readonly object _sync = new();
    private readonly List<Entry> _running = new();

    public IDisposable Begin(string sessionId, IEnumerable<string> rootPaths)
    {
        var entry = new Entry(this, sessionId, rootPaths.Select(Normalize).Where(p => p.Length > 0).ToArray());
        lock (_sync)
        {
            _running.Add(entry);
        }
        return entry;
    }

    public bool IsRunning(string sessionId, IEnumerable<string> rootPaths)
    {
        var paths = rootPaths.Select(Normalize).Where(p => p.Length > 0).ToArray();
        lock (_sync)
        {
            return _running.Any(e =>
                string.Equals(e.SessionId, sessionId, StringComparison.Ordinal) ||
                e.Roots.Any(r => paths.Contains(r, PathComparer)));
        }
    }

    private static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private sealed class Entry(SessionTurnTracker owner, string sessionId, string[] roots) : IDisposable
    {
        public string SessionId { get; } = sessionId;
        public string[] Roots { get; } = roots;

        public void Dispose()
        {
            lock (owner._sync)
            {
                owner._running.Remove(this);
            }
        }
    }
}
