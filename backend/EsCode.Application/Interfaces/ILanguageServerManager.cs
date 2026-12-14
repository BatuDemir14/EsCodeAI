using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Language servers (one process per workspace root and language, started lazily over stdio) and the
/// diagnostics they publish. A server is only started when the terminal approval policy would run the
/// equivalent check command without asking, or after the user started it explicitly.
/// </summary>
public interface ILanguageServerManager
{
    /// <summary>Language id that handles the file, or null when no configured server does.</summary>
    string? LanguageOf(string relativePath);

    /// <summary>States of every configured server for a root (no process is started).</summary>
    Task<IReadOnlyList<LanguageServerStatusInfo>> GetStatusAsync(string rootPath, CancellationToken ct = default);

    /// <summary>
    /// Sends the file (its current content on disk) to the server of its language, starting the server when
    /// allowed. An agent-triggered start also needs <paramref name="agentContext"/>, whose active mode must grant
    /// the terminal permission the equivalent check command needs; without it only an already running server is
    /// used. Never throws for a missing or failing server: the result says why nothing was sent.
    /// </summary>
    Task<DocumentSyncResult> SyncDocumentAsync(
        string rootPath,
        string relativePath,
        DiagnosticsTrigger trigger,
        ToolExecutionContext? agentContext = null,
        CancellationToken ct = default);

    /// <summary>The user's explicit approval: starts the server of <paramref name="language"/> for the root.</summary>
    Task<IReadOnlyList<LanguageServerStatusInfo>> StartAsync(string rootPath, string language, CancellationToken ct = default);

    /// <summary>Stops the servers of a root (all languages when <paramref name="language"/> is null) and forgets their diagnostics.</summary>
    Task StopAsync(string rootPath, string? language = null, CancellationToken ct = default);

    /// <summary>Last published diagnostics of a root, or of one of its files; files without diagnostics are left out.</summary>
    IReadOnlyList<FileDiagnostics> GetDiagnostics(string rootPath, string? relativePath = null);

    /// <summary>Subscribes to diagnostics and state changes; dispose the result to unsubscribe.</summary>
    IDisposable Subscribe(Action<DiagnosticsChange> listener);
}
