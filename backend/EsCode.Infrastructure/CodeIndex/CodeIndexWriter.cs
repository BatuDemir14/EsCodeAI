using System.Globalization;
using EsCode.Infrastructure.CodeIndex.Extraction;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.CodeIndex;

/// <summary>Writes to one index over an open connection. Every statement is parameterised.</summary>
internal sealed class CodeIndexWriter
{
    /// <summary>A top-level name declared in more files than this says nothing about which file is meant.</summary>
    private const int MaxFilesPerAmbiguousName = 5;

    private readonly SqliteConnection _connection;

    public CodeIndexWriter(SqliteConnection connection)
    {
        _connection = connection;
    }

    public Dictionary<string, IndexedFileRow> LoadFiles()
    {
        var files = new Dictionary<string, IndexedFileRow>(StringComparer.Ordinal);
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT id, path, hash, mtime, size FROM files;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var row = new IndexedFileRow(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3), reader.GetInt64(4));
            files[row.Path] = row;
        }

        return files;
    }

    public SqliteTransaction BeginTransaction() => _connection.BeginTransaction();

    public void DeleteFile(string path, SqliteTransaction? transaction = null)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM files WHERE path = $path;";
        command.Parameters.AddWithValue("$path", path);
        command.ExecuteNonQuery();
    }

    /// <summary>True when the index holds at least one file below the given folder path.</summary>
    public bool HasFilesBelow(string folder)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM files WHERE substr(path, 1, $length) = $prefix);";
        var prefix = folder.TrimEnd('/') + "/";
        command.Parameters.AddWithValue("$prefix", prefix);
        command.Parameters.AddWithValue("$length", prefix.Length);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
    }

    public void TouchFile(ScannedFile file, SqliteTransaction? transaction = null)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE files SET mtime = $mtime, size = $size WHERE path = $path;";
        command.Parameters.AddWithValue("$mtime", file.ModifiedTicks);
        command.Parameters.AddWithValue("$size", file.Size);
        command.Parameters.AddWithValue("$path", file.RelativePath);
        command.ExecuteNonQuery();
    }

    /// <summary>Replaces everything stored for a file with a fresh extraction.</summary>
    public void ReplaceFile(ScannedFile file, string hash, FileExtraction extraction, SqliteTransaction transaction)
    {
        DeleteFile(file.RelativePath, transaction);

        long fileId;
        using (var insert = _connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText =
                "INSERT INTO files(path, hash, lang, mtime, size) VALUES($path, $hash, $lang, $mtime, $size) RETURNING id;";
            insert.Parameters.AddWithValue("$path", file.RelativePath);
            insert.Parameters.AddWithValue("$hash", hash);
            insert.Parameters.AddWithValue("$lang", extraction.Language);
            insert.Parameters.AddWithValue("$mtime", file.ModifiedTicks);
            insert.Parameters.AddWithValue("$size", file.Size);
            fileId = Convert.ToInt64(insert.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        if (extraction.Symbols.Count > 0)
        {
            using var symbol = _connection.CreateCommand();
            symbol.Transaction = transaction;
            symbol.CommandText =
                "INSERT INTO symbols(file_id, name, kind, container, start_line, end_line, signature) " +
                "VALUES($file, $name, $kind, $container, $start, $end, $signature);";
            var name = symbol.Parameters.Add("$name", SqliteType.Text);
            var kind = symbol.Parameters.Add("$kind", SqliteType.Text);
            var container = symbol.Parameters.Add("$container", SqliteType.Text);
            var start = symbol.Parameters.Add("$start", SqliteType.Integer);
            var end = symbol.Parameters.Add("$end", SqliteType.Integer);
            var signature = symbol.Parameters.Add("$signature", SqliteType.Text);
            symbol.Parameters.AddWithValue("$file", fileId);
            foreach (var item in extraction.Symbols)
            {
                name.Value = item.Name;
                kind.Value = item.Kind;
                container.Value = (object?)item.Container ?? DBNull.Value;
                start.Value = item.StartLine;
                end.Value = item.EndLine;
                signature.Value = item.Signature;
                symbol.ExecuteNonQuery();
            }
        }

        if (extraction.Edges.Count > 0)
        {
            using var edge = _connection.CreateCommand();
            edge.Transaction = transaction;
            edge.CommandText =
                "INSERT INTO edges(file_id, kind, source, target, target_path, line) " +
                "VALUES($file, $kind, $source, $target, $targetPath, $line);";
            var kind = edge.Parameters.Add("$kind", SqliteType.Text);
            var source = edge.Parameters.Add("$source", SqliteType.Text);
            var target = edge.Parameters.Add("$target", SqliteType.Text);
            var targetPath = edge.Parameters.Add("$targetPath", SqliteType.Text);
            var line = edge.Parameters.Add("$line", SqliteType.Integer);
            edge.Parameters.AddWithValue("$file", fileId);
            foreach (var item in extraction.Edges)
            {
                kind.Value = item.Kind;
                source.Value = (object?)item.Source ?? DBNull.Value;
                target.Value = item.Target;
                targetPath.Value = (object?)item.TargetPath ?? DBNull.Value;
                line.Value = item.Line;
                edge.ExecuteNonQuery();
            }
        }
    }

    public void SetUpdatedNow()
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            "INSERT INTO meta(key, value) VALUES('updated_utc', $now) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Recomputes, for every file, how many other files depend on it: they import it, or they call,
    /// reference or derive from a top-level symbol it declares.
    /// </summary>
    public void RecomputeDegrees()
    {
        var keyToFiles = new Dictionary<string, List<long>>(StringComparer.Ordinal);
        var nameToFiles = new Dictionary<string, HashSet<long>>(StringComparer.Ordinal);
        var allFiles = new List<long>();

        using (var files = _connection.CreateCommand())
        {
            files.CommandText = "SELECT id, path FROM files;";
            using var reader = files.ExecuteReader();
            while (reader.Read())
            {
                long id = reader.GetInt64(0);
                allFiles.Add(id);
                foreach (var key in ImportPaths.KeysAnsweredBy(reader.GetString(1)))
                {
                    if (!keyToFiles.TryGetValue(key, out var list)) keyToFiles[key] = list = [];
                    list.Add(id);
                }
            }
        }

        using (var symbols = _connection.CreateCommand())
        {
            symbols.CommandText = "SELECT file_id, name FROM symbols WHERE container IS NULL;";
            using var reader = symbols.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(1);
                if (!nameToFiles.TryGetValue(name, out var set)) nameToFiles[name] = set = [];
                set.Add(reader.GetInt64(0));
            }
        }

        var dependents = new Dictionary<long, HashSet<long>>();
        void Link(long from, long to)
        {
            if (from == to) return;
            if (!dependents.TryGetValue(to, out var set)) dependents[to] = set = [];
            set.Add(from);
        }

        using (var edges = _connection.CreateCommand())
        {
            edges.CommandText = "SELECT file_id, kind, target, target_path FROM edges WHERE kind <> $defines;";
            edges.Parameters.AddWithValue("$defines", CodeEdgeKinds.Defines);
            using var reader = edges.ExecuteReader();
            while (reader.Read())
            {
                long from = reader.GetInt64(0);
                if (!reader.IsDBNull(3) && keyToFiles.TryGetValue(reader.GetString(3), out var imported))
                {
                    foreach (var to in imported) Link(from, to);
                }

                if (reader.GetString(1) != CodeEdgeKinds.Imports &&
                    nameToFiles.TryGetValue(reader.GetString(2), out var declaring) &&
                    declaring.Count <= MaxFilesPerAmbiguousName)
                {
                    foreach (var to in declaring) Link(from, to);
                }
            }
        }

        using var transaction = _connection.BeginTransaction();
        using var update = _connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE files SET degree = $degree WHERE id = $id AND degree <> $degree;";
        var degree = update.Parameters.Add("$degree", SqliteType.Integer);
        var fileId = update.Parameters.Add("$id", SqliteType.Integer);
        foreach (var id in allFiles)
        {
            degree.Value = dependents.TryGetValue(id, out var set) ? set.Count : 0;
            fileId.Value = id;
            update.ExecuteNonQuery();
        }

        transaction.Commit();
    }
}
