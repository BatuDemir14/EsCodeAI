using EsCode.Application.Interfaces;
using EsCode.Application.Services.Rules;

namespace EsCode.Application.Services;

public sealed class SessionTurnTracker : ISessionTurnTracker
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private readonly object _sync = new();
    private readonly List<Entry> _active = new();

    public IDisposable? TryBeginTurn(string sessionId, IEnumerable<string> rootPaths) =>
        TryBegin(isRestore: false, sessionId, rootPaths);

    public IDisposable? TryBeginRestore(string sessionId, IEnumerable<string> rootPaths) =>
        TryBegin(isRestore: true, sessionId, rootPaths);

    private Entry? TryBegin(bool isRestore, string sessionId, IEnumerable<string> rootPaths)
    {
        // Resolved outside the lock (it touches the disk); the check and the registration share the lock.
        var roots = rootPaths.Select(RealPath).Where(p => p.Length > 0).Distinct(PathComparer).ToArray();
        var entry = new Entry(this, isRestore, sessionId, roots);
        lock (_sync)
        {
            foreach (var other in _active)
            {
                // Two turns may share a folder; anything involving a restore may not.
                if (!isRestore && !other.IsRestore) continue;
                if (string.Equals(other.SessionId, sessionId, StringComparison.Ordinal) ||
                    other.Roots.Any(r => roots.Contains(r, PathComparer)))
                {
                    return null;
                }
            }
            _active.Add(entry);
        }
        return entry;
    }

    private static string RealPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            var full = Path.GetFullPath(path);
            return Path.TrimEndingDirectorySeparator(WorkspacePathGuard.ResolveRealPath(full) ?? full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private sealed class Entry(SessionTurnTracker owner, bool isRestore, string sessionId, string[] roots) : IDisposable
    {
        public bool IsRestore { get; } = isRestore;
        public string SessionId { get; } = sessionId;
        public string[] Roots { get; } = roots;

        public void Dispose()
        {
            lock (owner._sync)
            {
                owner._active.Remove(this);
            }
        }
    }
}
