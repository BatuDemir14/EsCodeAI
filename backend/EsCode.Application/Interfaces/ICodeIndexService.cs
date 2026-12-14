using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>
/// The code graph index: one SQLite database per workspace root, stored in the application data directory
/// (never inside the project). Queries return nothing for a root that has no index.
/// </summary>
public interface ICodeIndexService
{
    bool HasIndex(string rootPath);

    CodeIndexStatus GetStatus(string rootPath);

    /// <summary>
    /// Queues a build for the background worker and returns at once. <paramref name="force"/> reprocesses
    /// every file; otherwise only files whose content changed. False when the folder does not exist.
    /// </summary>
    bool RequestBuild(string rootPath, bool force);

    /// <summary>Runs a build now, on the caller. Used by the background worker and by tests.</summary>
    Task<CodeIndexRunResult> BuildAsync(string rootPath, bool force, CancellationToken ct = default);

    /// <summary>
    /// A file was written, deleted or moved: its records are brought up to date, at once when the index is
    /// idle and by the background worker otherwise. Does nothing for a root without an index.
    /// </summary>
    void NotifyFileChanged(string rootPath, string relativePath);

    /// <summary>Cancels a running build of the root and removes its index. False when there was none.</summary>
    Task<bool> DeleteAsync(string rootPath, CancellationToken ct = default);

    /// <summary>Processes queued work until <paramref name="stoppingToken"/> is cancelled.</summary>
    Task RunQueueAsync(CancellationToken stoppingToken);

    IReadOnlyList<CodeSymbolInfo> SearchSymbols(string rootPath, string query, int limit);

    IReadOnlyList<CodeSymbolInfo> FindDefinitions(string rootPath, string symbol, int limit);

    IReadOnlyList<CodeReferenceInfo> FindReferences(string rootPath, string symbol, int limit);

    IReadOnlyList<CodeSymbolInfo> GetFileOutline(string rootPath, string relativePath, int limit);

    /// <summary>Files that import the given file or use a top-level symbol it declares.</summary>
    IReadOnlyList<CodeReferenceInfo> GetDependents(string rootPath, string relativePath, int limit);

    /// <summary>The most depended-on files with their top-level symbols, in a stable order.</summary>
    IReadOnlyList<CodeMapFile> GetMap(string rootPath, int maxFiles);
}
