using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// Owns the language-server sessions: one per (workspace root, language), started lazily on the first file of
/// that language when <see cref="LanguageServerLaunchPolicy"/> allows, shut down after
/// <see cref="LanguageServerOptions.IdleTimeout"/> without use, on request (workspace closed) and when the app
/// exits (disposal kills every process tree). Keeps the last diagnostics per file and streams changes.
/// </summary>
public sealed class LanguageServerManager : ILanguageServerManager, IAsyncDisposable, IDisposable
{
    private readonly LanguageServerOptions _options;
    private readonly LanguageServerLaunchPolicy _policy;
    private readonly Dictionary<string, LanguageServerSession> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string State, string? Message)> _ended = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _rootPaths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, IReadOnlyList<DiagnosticEntry>>> _diagnostics = new(StringComparer.Ordinal);
    private readonly List<Action<DiagnosticsChange>> _listeners = [];
    private readonly Lock _lock = new();
    private readonly Timer _idleTimer;
    private bool _disposed;

    public LanguageServerManager(
        LanguageServerOptions options, ISettingsService settings, ITerminalApprovalService approvals, IModePolicyService modes)
    {
        _options = options;
        _policy = new LanguageServerLaunchPolicy(settings, approvals, modes);
        _idleTimer = new Timer(_ => _ = StopIdleAsync(), null, options.IdleCheckInterval, options.IdleCheckInterval);
    }

    public string? LanguageOf(string relativePath) => DefinitionFor(relativePath)?.Language;

    public async Task<IReadOnlyList<LanguageServerStatusInfo>> GetStatusAsync(string rootPath, CancellationToken ct = default)
    {
        var rootKey = RootRelativePaths.Key(rootPath);
        var result = new List<LanguageServerStatusInfo>();
        foreach (var definition in _options.Enabled ? _options.Servers : [])
        {
            var key = SessionKey(rootKey, definition.Language);
            LanguageServerSession? session;
            (string State, string? Message) ended;
            bool hasEnded;
            lock (_lock)
            {
                _sessions.TryGetValue(key, out session);
                hasEnded = _ended.TryGetValue(key, out ended);
            }

            var executable = ExecutableLocator.Find(definition.Command, _options.ExtraSearchDirectories);
            string state;
            string? message = null;
            if (session is not null)
            {
                (state, message) = (session.State, session.Message);
            }
            else if (executable is null)
            {
                state = LanguageServerStates.NotInstalled;
                message = "Kurulu değil.";
            }
            else if (hasEnded)
            {
                (state, message) = ended;
            }
            else if (await _policy.WhyNotAsync(key, definition, DiagnosticsTrigger.Editor, null, ct) is null)
            {
                state = LanguageServerStates.Idle;
            }
            else
            {
                state = LanguageServerStates.ApprovalRequired;
                message = $"Proje kodunu çalıştırır ('{definition.EquivalentCheckCommand}' gibi); başlatmak için onay gerekli.";
            }

            result.Add(new LanguageServerStatusInfo(
                definition.Language,
                definition.DisplayName,
                state,
                definition.Command,
                state == LanguageServerStates.NotInstalled ? definition.InstallHint : null,
                message,
                session?.ProcessId));
        }
        return result;
    }

    public async Task<DocumentSyncResult> SyncDocumentAsync(
        string rootPath, string relativePath, DiagnosticsTrigger trigger, ToolExecutionContext? agentContext = null, CancellationToken ct = default)
    {
        var definition = _options.Enabled ? DefinitionFor(relativePath) : null;
        if (definition is null) return DocumentSyncResult.Skipped(null, "no language server for this file");

        var fullPath = Path.GetFullPath(Path.Combine(rootPath, relativePath));
        var relative = RootRelativePaths.Relative(rootPath, fullPath);
        if (relative is null) return DocumentSyncResult.Skipped(definition.Language, "outside the workspace root");
        var info = new FileInfo(fullPath);
        if (!info.Exists || info.Length > _options.MaxFileBytes) return DocumentSyncResult.Skipped(definition.Language, "file missing or too large");

        var (session, whyNot) = await GetOrStartSessionAsync(rootPath, definition, trigger, agentContext, explicitStart: false, ct);
        if (session is null) return DocumentSyncResult.Skipped(definition.Language, whyNot ?? LanguageServerSkipReasons.Failed);
        if (session.State == LanguageServerStates.Failed) return DocumentSyncResult.Skipped(definition.Language, LanguageServerSkipReasons.Failed);

        var text = await File.ReadAllTextAsync(fullPath, ct);
        var languageId = definition.LanguageIds[Path.GetExtension(relative).ToLowerInvariant()];
        var publish = await session.SyncAsync(relative, fullPath, languageId, text, ct);
        return new DocumentSyncResult(true, definition.Language, null, publish);
    }

    public async Task<IReadOnlyList<LanguageServerStatusInfo>> StartAsync(string rootPath, string language, CancellationToken ct = default)
    {
        var definition = _options.Enabled
            ? _options.Servers.FirstOrDefault(s => s.Language.Equals(language, StringComparison.OrdinalIgnoreCase))
            : null;
        if (definition is null) throw new ArgumentException($"Unknown language server '{language}'.");
        if (!Directory.Exists(rootPath)) throw new DirectoryNotFoundException($"Folder '{rootPath}' does not exist.");

        var key = SessionKey(RootRelativePaths.Key(rootPath), definition.Language);
        _policy.ApproveByUser(key);
        lock (_lock)
        {
            _ended.Remove(key);
            if (_sessions.TryGetValue(key, out var stale) && stale.State == LanguageServerStates.Failed)
            {
                _sessions.Remove(key);
                _ = stale.DisposeAsync().AsTask();
            }
        }
        await GetOrStartSessionAsync(rootPath, definition, DiagnosticsTrigger.Editor, null, explicitStart: true, ct);
        return await GetStatusAsync(rootPath, ct);
    }

    public async Task StopAsync(string rootPath, string? language = null, CancellationToken ct = default)
    {
        var rootKey = RootRelativePaths.Key(rootPath);
        var stopping = new List<LanguageServerSession>();
        lock (_lock)
        {
            foreach (var definition in _options.Servers.Where(s => language is null || s.Language.Equals(language, StringComparison.OrdinalIgnoreCase)))
            {
                var key = SessionKey(rootKey, definition.Language);
                _ended.Remove(key);
                if (_sessions.Remove(key, out var session)) stopping.Add(session);
            }
        }
        foreach (var session in stopping)
        {
            await session.DisposeAsync();
        }
        ClearDiagnostics(rootKey, language);
        await PublishStatusAsync(rootPath);
    }

    public IReadOnlyList<FileDiagnostics> GetDiagnostics(string rootPath, string? relativePath = null)
    {
        var rootKey = RootRelativePaths.Key(rootPath);
        var wanted = relativePath?.Replace('\\', '/').TrimStart('/');
        lock (_lock)
        {
            if (!_diagnostics.TryGetValue(rootKey, out var files)) return [];
            return files
                .Where(f => f.Value.Count > 0 && (wanted is null || string.Equals(f.Key, wanted, RootRelativePaths.PathComparison)))
                .OrderBy(f => f.Key, StringComparer.Ordinal)
                .Select(f => new FileDiagnostics(f.Key, f.Value))
                .ToList();
        }
    }

    public IDisposable Subscribe(Action<DiagnosticsChange> listener)
    {
        lock (_lock) _listeners.Add(listener);
        return new Subscription(() =>
        {
            lock (_lock) _listeners.Remove(listener);
        });
    }

    /// <summary>The running session, or a new one when the policy allows a start; otherwise null and the reason.</summary>
    private async Task<(LanguageServerSession? Session, string? WhyNot)> GetOrStartSessionAsync(
        string rootPath,
        LanguageServerDefinition definition,
        DiagnosticsTrigger trigger,
        ToolExecutionContext? agentContext,
        bool explicitStart,
        CancellationToken ct)
    {
        var rootKey = RootRelativePaths.Key(rootPath);
        var key = SessionKey(rootKey, definition.Language);
        lock (_lock)
        {
            if (_disposed) return (null, LanguageServerSkipReasons.Failed);
            // An already running server is used whoever asks: syncing a file starts nothing new.
            if (_sessions.TryGetValue(key, out var existing))
            {
                existing.Touch();
                return (existing, null);
            }
            if (!explicitStart && _ended.TryGetValue(key, out var ended) && ended.State == LanguageServerStates.Failed)
            {
                return (null, LanguageServerSkipReasons.Failed);
            }
        }

        var executable = ExecutableLocator.Find(definition.Command, _options.ExtraSearchDirectories);
        if (executable is null) return (null, LanguageServerSkipReasons.NotInstalled);
        if (!explicitStart && await _policy.WhyNotAsync(key, definition, trigger, agentContext, ct) is { } whyNot)
        {
            await PublishStatusAsync(rootPath);
            return (null, whyNot);
        }

        LanguageServerSession session;
        lock (_lock)
        {
            if (_disposed) return (null, LanguageServerSkipReasons.Failed);
            if (_sessions.TryGetValue(key, out var raced)) return (raced, null);
            _rootPaths[rootKey] = rootPath;
            _ended.Remove(key);
            session = new LanguageServerSession(
                definition,
                rootPath,
                executable,
                _options,
                (path, diagnostics) => OnDiagnostics(rootKey, path, diagnostics),
                () => _ = PublishStatusAsync(rootPath));
            _sessions[key] = session;
        }
        session.Start();
        return (session, null);
    }

    private void OnDiagnostics(string rootKey, string relativePath, IReadOnlyList<DiagnosticEntry> diagnostics)
    {
        string rootPath;
        lock (_lock)
        {
            if (!_diagnostics.TryGetValue(rootKey, out var files))
            {
                files = new Dictionary<string, IReadOnlyList<DiagnosticEntry>>(StringComparer.Ordinal);
                _diagnostics[rootKey] = files;
            }
            files[relativePath] = diagnostics;
            rootPath = _rootPaths.GetValueOrDefault(rootKey, rootKey);
        }
        Notify(new DiagnosticsChange(DiagnosticsChange.DiagnosticsType, rootPath, relativePath, diagnostics));
    }

    private void ClearDiagnostics(string rootKey, string? language)
    {
        List<string> cleared;
        string rootPath;
        lock (_lock)
        {
            if (!_diagnostics.TryGetValue(rootKey, out var files)) return;
            cleared = files.Keys.Where(path => language is null || string.Equals(LanguageOf(path), language, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var path in cleared) files.Remove(path);
            rootPath = _rootPaths.GetValueOrDefault(rootKey, rootKey);
        }
        foreach (var path in cleared)
        {
            Notify(new DiagnosticsChange(DiagnosticsChange.DiagnosticsType, rootPath, path, []));
        }
    }

    private async Task PublishStatusAsync(string rootPath)
    {
        try
        {
            var servers = await GetStatusAsync(rootPath);
            Notify(new DiagnosticsChange(DiagnosticsChange.StatusType, rootPath, Servers: servers));
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or IOException)
        {
            // Shutting down.
        }
    }

    private void Notify(DiagnosticsChange change)
    {
        Action<DiagnosticsChange>[] listeners;
        lock (_lock) listeners = [.. _listeners];
        foreach (var listener in listeners)
        {
            try
            {
                listener(change);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A broken subscriber (closed stream) must not affect the others.
            }
        }
    }

    /// <summary>Stops the servers unused for longer than the idle timeout. Called by a timer; public for tests.</summary>
    internal async Task StopIdleAsync()
    {
        var limit = (long)_options.IdleTimeout.TotalMilliseconds;
        var now = Environment.TickCount64;
        var idle = new List<(string Key, string RootPath, LanguageServerSession Session)>();
        lock (_lock)
        {
            foreach (var (key, session) in _sessions)
            {
                if (now - session.LastUsedTicks >= limit) idle.Add((key, _rootPaths.GetValueOrDefault(RootOf(key), RootOf(key)), session));
            }
            foreach (var (key, _, _) in idle)
            {
                _sessions.Remove(key);
                _ended[key] = (LanguageServerStates.Stopped, "10 dakika kullanılmadığı için kapatıldı.");
            }
        }
        foreach (var (_, rootPath, session) in idle)
        {
            await session.DisposeAsync();
            await PublishStatusAsync(rootPath);
        }
    }

    private LanguageServerDefinition? DefinitionFor(string relativePath)
    {
        var extension = Path.GetExtension(relativePath ?? string.Empty).ToLowerInvariant();
        return extension.Length == 0 ? null : _options.Servers.FirstOrDefault(s => s.LanguageIds.ContainsKey(extension));
    }

    private static string SessionKey(string rootKey, string language) => rootKey + "\n" + language;

    private static string RootOf(string sessionKey) => sessionKey[..sessionKey.LastIndexOf('\n')];

    public async ValueTask DisposeAsync()
    {
        List<LanguageServerSession> sessions;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            sessions = [.. _sessions.Values];
            _sessions.Clear();
        }
        await _idleTimer.DisposeAsync();
        await Task.WhenAll(sessions.Select(s => s.DisposeAsync().AsTask()));
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
