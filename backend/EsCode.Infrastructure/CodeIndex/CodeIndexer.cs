using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using EsCode.Application.Models;
using EsCode.Infrastructure.CodeIndex.Extraction;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.CodeIndex;

/// <summary>
/// Brings one index in line with the files on disk. A file is re-extracted only when its content hash
/// changed (size and write time are a shortcut that avoids reading unchanged files).
/// </summary>
internal sealed class CodeIndexer
{
    private const int FilesPerTransaction = 200;

    private readonly CodeIndexDatabase _database;
    private readonly CodeIndexFileScanner _scanner;
    private readonly SymbolExtractorRegistry _extractors;

    public CodeIndexer(CodeIndexDatabase database, CodeIndexFileScanner scanner, SymbolExtractorRegistry extractors)
    {
        _database = database;
        _scanner = scanner;
        _extractors = extractors;
    }

    /// <param name="force">Re-extract every file, whatever its hash.</param>
    /// <param name="progress">Called with (files handled so far, files to handle).</param>
    public CodeIndexRunResult Run(bool force, Action<int, int>? progress, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var scanned = _scanner.Scan(ct);

        using var connection = _database.OpenOrCreate();
        var writer = new CodeIndexWriter(connection);
        var known = writer.LoadFiles();
        var onDisk = new HashSet<string>(scanned.Select(f => f.RelativePath), StringComparer.Ordinal);

        int removed = 0;
        using (var transaction = writer.BeginTransaction())
        {
            foreach (var path in known.Keys.Where(p => !onDisk.Contains(p)))
            {
                writer.DeleteFile(path, transaction);
                removed++;
            }

            transaction.Commit();
        }

        int processed = 0;
        int handled = 0;
        SqliteTransaction? batch = null;
        int inBatch = 0;
        try
        {
            foreach (var file in scanned)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Invoke(handled++, scanned.Count);

                known.TryGetValue(file.RelativePath, out var existing);
                if (!force && existing is not null && existing.ModifiedTicks == file.ModifiedTicks && existing.Size == file.Size)
                {
                    continue;
                }

                batch ??= writer.BeginTransaction();
                var outcome = Apply(writer, batch, file, existing, force);
                if (outcome == FileOutcome.Processed) processed++;
                if (outcome == FileOutcome.Dropped && existing is not null) removed++;

                if (++inBatch >= FilesPerTransaction)
                {
                    batch.Commit();
                    batch.Dispose();
                    batch = null;
                    inBatch = 0;
                }
            }

            batch?.Commit();
        }
        finally
        {
            batch?.Dispose();
        }

        progress?.Invoke(scanned.Count, scanned.Count);
        writer.RecomputeDegrees();
        writer.SetUpdatedNow();
        return new CodeIndexRunResult(scanned.Count, processed, removed, watch.ElapsedMilliseconds);
    }

    /// <summary>Updates the records of one path: re-extracted when changed, removed when gone or no longer qualifying.</summary>
    public CodeIndexRunResult RunSingle(string relativePath)
    {
        var watch = Stopwatch.StartNew();
        relativePath = relativePath.Replace('\\', '/').Trim('/');
        var file = _scanner.Probe(relativePath);

        using var connection = _database.OpenOrCreate();
        var writer = new CodeIndexWriter(connection);
        var existing = writer.LoadFiles().GetValueOrDefault(relativePath);

        var outcome = FileOutcome.Unchanged;
        using (var transaction = writer.BeginTransaction())
        {
            if (file is null)
            {
                if (existing is not null)
                {
                    writer.DeleteFile(relativePath, transaction);
                    outcome = FileOutcome.Dropped;
                }
            }
            else
            {
                outcome = Apply(writer, transaction, file, existing, force: false);
            }

            transaction.Commit();
        }

        if (outcome != FileOutcome.Unchanged)
        {
            writer.RecomputeDegrees();
            writer.SetUpdatedNow();
        }

        return new CodeIndexRunResult(
            file is null ? 0 : 1,
            outcome == FileOutcome.Processed ? 1 : 0,
            outcome == FileOutcome.Dropped && existing is not null ? 1 : 0,
            watch.ElapsedMilliseconds);
    }

    private FileOutcome Apply(CodeIndexWriter writer, SqliteTransaction transaction, ScannedFile file, IndexedFileRow? existing, bool force)
    {
        byte[] content;
        try
        {
            content = ReadCapped(file.FullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FileOutcome.Unchanged;
        }

        if (content.Length > CodeIndexFileScanner.MaxFileBytes || CodeIndexFileScanner.LooksBinary(content))
        {
            if (existing is not null) writer.DeleteFile(file.RelativePath, transaction);
            return FileOutcome.Dropped;
        }

        var hash = Convert.ToHexString(SHA256.HashData(content));
        if (!force && existing is not null && existing.Hash == hash)
        {
            writer.TouchFile(file, transaction);
            return FileOutcome.Unchanged;
        }

        var text = Encoding.UTF8.GetString(content);
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        var extraction = _extractors.Extract(file.RelativePath, text);
        writer.ReplaceFile(file, hash, extraction, transaction);
        return FileOutcome.Processed;
    }

    /// <summary>Reads at most one byte more than the size limit, so a file that grew after the scan is still bounded.</summary>
    private static byte[] ReadCapped(string fullPath)
    {
        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[(int)Math.Min(stream.Length, CodeIndexFileScanner.MaxFileBytes + 1)];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer, total, buffer.Length - total);
            if (read == 0) break;
            total += read;
        }

        return total == buffer.Length ? buffer : buffer[..total];
    }

    private enum FileOutcome
    {
        Unchanged,
        Processed,
        Dropped
    }
}
