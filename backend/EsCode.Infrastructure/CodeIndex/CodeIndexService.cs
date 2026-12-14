using System.Collections.Concurrent;
using System.Threading.Channels;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.CodeIndex;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.CodeIndex.Extraction;
using EsCode.Infrastructure.CodeIndex.Graph;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EsCode.Infrastructure.CodeIndex;

/// <summary>
/// Owns the code indexes: builds run one at a time per root on the background queue (or on the caller for
/// <see cref="BuildAsync"/>), queries open their own read connection and never wait for a build.
/// </summary>
public sealed class CodeIndexService : ICodeIndexService
{
    private const int MaxResults = 50;

    private readonly IAppDataPaths _paths;
    private readonly ISettingsService _settings;
    private readonly ILogger<CodeIndexService> _logger;
    private readonly SymbolExtractorRegistry _extractors = SymbolExtractorRegistry.CreateDefault();
    private readonly ConcurrentDictionary<string, CodeIndexRootState?> _roots = new(StringComparer.Ordinal);
    private readonly Channel<CodeIndexJob> _queue = Channel.CreateUnbounded<CodeIndexJob>();

    public CodeIndexService(IAppDataPaths paths, ISettingsService settings, ILogger<CodeIndexService>? logger = null)
    {
        _paths = paths;
        _settings = settings;
        _logger = logger ?? NullLogger<CodeIndexService>.Instance;
    }

    public bool HasIndex(string rootPath) => StateFor(rootPath)?.Database.Exists == true;

    public CodeIndexStatus GetStatus(string rootPath)
    {
        var state = StateFor(rootPath);
        if (state is null)
        {
            return new CodeIndexStatus(rootPath, false, CodeIndexStatus.StateNone, 0, 0, 0, null, 0, 0, null, null, null);
        }

        // The activity is read before the counts: a status that says "ready" then always carries the counts
        // of the finished build, never the ones from just before it ended.
        var running = state.Activity;
        bool queued = Volatile.Read(ref state.QueuedBuilds) > 0;
        bool exists = state.Database.Exists;
        var counts = Read(state, reader => reader.Counts(), (0, 0, 0, null));
        string activity = running
            ?? (queued ? CodeIndexStatus.StateQueued
                : state.Error is not null ? CodeIndexStatus.StateFailed
                : exists ? CodeIndexStatus.StateReady
                : CodeIndexStatus.StateNone);
        return new CodeIndexStatus(
            state.Database.RealRoot,
            exists,
            activity,
            counts.Item1,
            counts.Item2,
            counts.Item3,
            counts.Item4,
            state.ProgressProcessed,
            state.ProgressTotal,
            state.Error,
            state.LastRun,
            _extractors.LastGrammarFailure is { } failure ? $"A tree-sitter grammar could not be loaded; the regex fallback was used ({failure})." : null);
    }

    public bool RequestBuild(string rootPath, bool force)
    {
        var state = StateFor(rootPath);
        if (state is null) return false;

        Interlocked.Increment(ref state.QueuedBuilds);
        _queue.Writer.TryWrite(new CodeIndexJob(rootPath, force, Volatile.Read(ref state.Generation)));
        return true;
    }

    public Task<CodeIndexRunResult> BuildAsync(string rootPath, bool force, CancellationToken ct = default) =>
        BuildAsync(rootPath, force, expectedGeneration: null, ct);

    /// <param name="expectedGeneration">For queued work: the build is dropped when the index was deleted since it was queued.</param>
    private async Task<CodeIndexRunResult> BuildAsync(string rootPath, bool force, int? expectedGeneration, CancellationToken ct)
    {
        var state = StateFor(rootPath) ?? throw new DirectoryNotFoundException($"Workspace folder not found: {rootPath}");
        var settings = await _settings.GetSettingsAsync(ct);

        await state.Gate.WaitAsync(ct);
        if (expectedGeneration is { } generation && Volatile.Read(ref state.Generation) != generation)
        {
            state.Gate.Release();
            return new CodeIndexRunResult(0, 0, 0, 0);
        }

        using var running = CancellationTokenSource.CreateLinkedTokenSource(ct);
        state.Begin(running);
        try
        {
            var indexer = new CodeIndexer(
                state.Database,
                new CodeIndexFileScanner(state.Database.RealRoot, settings.IgnoredDirectories),
                _extractors);
            var token = running.Token;
            var result = await Task.Run(() => indexer.Run(force, state.Report, token), token);
            state.End(result, null);
            if (_extractors.LastGrammarFailure is { } failure && _logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning("Code index: a tree-sitter grammar could not be loaded, the regex fallback was used ({Failure}).", failure);
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            state.End(null, null);
            throw;
        }
        catch (Exception ex)
        {
            state.End(null, ex.Message);
            throw;
        }
        finally
        {
            state.Gate.Release();
        }
    }

    public void NotifyFileChanged(string rootPath, string relativePath)
    {
        var state = StateFor(rootPath);
        if (state is null || !state.Database.Exists) return;

        // Folder-level changes (delete, move) are picked up by an incremental build.
        var full = Path.Combine(state.Database.RealRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (Directory.Exists(full) || HasFilesBelow(state, relativePath))
        {
            RequestBuild(rootPath, force: false);
            return;
        }

        if (!state.Gate.Wait(0))
        {
            _queue.Writer.TryWrite(new CodeIndexJob(rootPath, Force: false, Volatile.Read(ref state.Generation), relativePath));
            return;
        }

        try
        {
            if (state.Database.Exists) RefreshFile(state, relativePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Code index: could not refresh {Path}; it is retried by the next build.", relativePath);
            }
        }
        finally
        {
            state.Gate.Release();
        }
    }

    public async Task<bool> DeleteAsync(string rootPath, CancellationToken ct = default)
    {
        var state = StateFor(rootPath);
        if (state is null) return false;

        Interlocked.Increment(ref state.Generation);
        state.CancelRunning();
        await state.Gate.WaitAsync(ct);
        try
        {
            bool existed = state.Database.Exists;
            state.Database.Delete();
            state.Reset();
            return existed;
        }
        finally
        {
            state.Gate.Release();
        }
    }

    public async Task RunQueueAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            var root = job.RootPath;
            var state = StateFor(root);
            try
            {
                if (job.RelativePath is null)
                {
                    if (state is null) continue;
                    try
                    {
                        await BuildAsync(root, job.Force, job.Generation, stoppingToken);
                    }
                    finally
                    {
                        // Counted as queued until the build is over, so the status never shows a gap
                        // between "queued" and "indexing".
                        Interlocked.Decrement(ref state.QueuedBuilds);
                    }
                }
                else if (state is not null)
                {
                    await state.Gate.WaitAsync(stoppingToken);
                    try
                    {
                        if (state.Database.Exists && Volatile.Read(ref state.Generation) == job.Generation)
                        {
                            RefreshFile(state, job.RelativePath);
                        }
                    }
                    finally
                    {
                        state.Gate.Release();
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Code index: build of {Root} was cancelled.", root);
                }
            }
            catch (Exception ex)
            {
                // The failure is kept in the root's status; the queue goes on with the next job.
                if (_logger.IsEnabled(LogLevel.Error))
                {
                    _logger.LogError(ex, "Code index: job for {Root} failed.", root);
                }
            }
        }
    }

    public IReadOnlyList<CodeSymbolInfo> SearchSymbols(string rootPath, string query, int limit) =>
        Query(rootPath, reader => reader.SearchSymbols(query ?? string.Empty, Cap(limit)));

    public IReadOnlyList<CodeSymbolInfo> FindDefinitions(string rootPath, string symbol, int limit) =>
        Query(rootPath, reader => reader.FindDefinitions(symbol ?? string.Empty, Cap(limit)));

    public IReadOnlyList<CodeReferenceInfo> FindReferences(string rootPath, string symbol, int limit) =>
        Query(rootPath, reader => reader.FindReferences(symbol ?? string.Empty, Cap(limit)));

    public IReadOnlyList<CodeSymbolInfo> GetFileOutline(string rootPath, string relativePath, int limit) =>
        Query(rootPath, reader => reader.GetFileOutline(NormalizePath(relativePath), Cap(limit)));

    public IReadOnlyList<CodeReferenceInfo> GetDependents(string rootPath, string relativePath, int limit) =>
        Query(rootPath, reader => reader.GetDependents(NormalizePath(relativePath), Cap(limit)));

    public IReadOnlyList<CodeMapFile> GetMap(string rootPath, int maxFiles) =>
        Query(rootPath, reader => reader.GetMap(Math.Clamp(maxFiles, 1, 100), maxSymbolsPerFile: 8));

    public CodeGraphResult QueryGraph(IReadOnlyList<WorkspaceRoot> roots, CodeGraphQuery query)
    {
        var label = (string.IsNullOrWhiteSpace(query.NodeId) ? query.Text : query.NodeId)?.Trim() ?? string.Empty;
        var opened = new List<GraphRoot>();
        var unindexed = new List<string>();
        try
        {
            foreach (var root in roots)
            {
                var state = StateFor(root.Path);
                if (state is not null && opened.Exists(o => o.RealPath == state.Database.RealRoot)) continue;
                if (state is null || !state.Database.Exists || TryOpen(state) is not { } connection)
                {
                    unindexed.Add(root.Name);
                    continue;
                }

                opened.Add(new GraphRoot(opened.Count, root.Name, state.Database.RealRoot, connection));
            }

            if (opened.Count == 0)
            {
                return CodeGraphResult.Empty(label, false, unindexed, query.EffectiveDepth, query.EffectiveMaxNodes);
            }

            return new WorkspaceGraphBuilder(opened, query, CodeLayerClassifier.Default).Build(label, unindexed);
        }
        catch (SqliteException)
        {
            // An index was deleted or replaced while it was read.
            return CodeGraphResult.Empty(label, false, roots.Select(r => r.Name).ToList(), query.EffectiveDepth, query.EffectiveMaxNodes);
        }
        finally
        {
            foreach (var root in opened) root.Dispose();
        }
    }

    private static SqliteConnection? TryOpen(CodeIndexRootState state)
    {
        try
        {
            return state.Database.Open();
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    private static int Cap(int limit) => Math.Clamp(limit, 1, MaxResults);

    private static string NormalizePath(string? path) => (path ?? string.Empty).Replace('\\', '/').Trim('/');

    private static bool HasFilesBelow(CodeIndexRootState state, string relativePath)
    {
        try
        {
            using var connection = state.Database.Open();
            return new CodeIndexWriter(connection).HasFilesBelow(NormalizePath(relativePath));
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    private void RefreshFile(CodeIndexRootState state, string relativePath)
    {
        var settings = _settings.GetSettingsAsync().GetAwaiter().GetResult();
        var indexer = new CodeIndexer(
            state.Database,
            new CodeIndexFileScanner(state.Database.RealRoot, settings.IgnoredDirectories),
            _extractors);
        var result = indexer.RunSingle(relativePath);
        state.End(result, state.Error);
    }

    private List<T> Query<T>(string rootPath, Func<CodeIndexReader, List<T>> query)
    {
        var state = StateFor(rootPath);
        return state is null ? [] : Read(state, query, []);
    }

    private static T Read<T>(CodeIndexRootState state, Func<CodeIndexReader, T> query, T whenMissing)
    {
        if (!state.Database.Exists) return whenMissing;
        try
        {
            using var connection = state.Database.Open();
            return query(new CodeIndexReader(connection));
        }
        catch (SqliteException)
        {
            // Deleted or not yet initialised by a build that is just starting.
            return whenMissing;
        }
    }

    /// <summary>State for a folder, keyed by its real path; null when the folder does not exist.</summary>
    private CodeIndexRootState? StateFor(string rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath)) return null;
        var real = WorkspacePathGuard.ResolveRealPath(rootPath);
        if (real is null || !Directory.Exists(real)) return null;
        return _roots.GetOrAdd(real, path => new CodeIndexRootState(new CodeIndexDatabase(_paths, path)));
    }
}
