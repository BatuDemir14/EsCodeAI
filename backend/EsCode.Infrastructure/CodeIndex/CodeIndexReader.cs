using System.Globalization;
using EsCode.Application.Models;
using EsCode.Infrastructure.CodeIndex.Extraction;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.CodeIndex;

/// <summary>Read queries over one index. User and model input only ever reaches SQL as parameters.</summary>
internal sealed class CodeIndexReader
{
    private const string SymbolColumns = "f.path, s.name, s.kind, s.start_line, s.end_line, s.signature, s.container";

    /// <summary>Types before members, so the declaration people usually mean comes first.</summary>
    private const string KindRank =
        "CASE s.kind WHEN 'class' THEN 0 WHEN 'interface' THEN 0 WHEN 'record' THEN 0 WHEN 'struct' THEN 0 " +
        "WHEN 'enum' THEN 1 WHEN 'type' THEN 1 WHEN 'function' THEN 2 WHEN 'method' THEN 3 ELSE 4 END";

    private const string EdgeRank =
        "CASE e.kind WHEN 'implements' THEN 0 WHEN 'inherits' THEN 1 WHEN 'references' THEN 2 WHEN 'calls' THEN 3 ELSE 4 END";

    private readonly SqliteConnection _connection;

    public CodeIndexReader(SqliteConnection connection)
    {
        _connection = connection;
    }

    public (int Files, int Symbols, int Edges, DateTime? UpdatedUtc) Counts()
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            "SELECT (SELECT COUNT(*) FROM files), (SELECT COUNT(*) FROM symbols), (SELECT COUNT(*) FROM edges), " +
            "(SELECT value FROM meta WHERE key = 'updated_utc');";
        using var reader = command.ExecuteReader();
        reader.Read();
        DateTime? updated = !reader.IsDBNull(3) &&
            DateTime.TryParse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed
                : null;
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), updated);
    }

    public List<CodeSymbolInfo> SearchSymbols(string query, int limit)
    {
        var terms = query.Split([' ', '\t', '.', ':'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0) return [];

        using var command = _connection.CreateCommand();
        var where = new List<string>();
        for (int i = 0; i < Math.Min(terms.Length, 6); i++)
        {
            where.Add($"(s.name LIKE $term{i} ESCAPE '\\' OR IFNULL(s.container, '') LIKE $term{i} ESCAPE '\\')");
            command.Parameters.AddWithValue($"$term{i}", "%" + EscapeLike(terms[i]) + "%");
        }

        command.CommandText =
            $"SELECT {SymbolColumns} FROM symbols s JOIN files f ON f.id = s.file_id WHERE {string.Join(" AND ", where)} " +
            "ORDER BY (s.name = $exact) DESC, (s.name = $exact COLLATE NOCASE) DESC, (s.name LIKE $prefix ESCAPE '\\') DESC, " +
            $"{KindRank}, length(s.name), f.path, s.start_line LIMIT $limit;";
        command.Parameters.AddWithValue("$exact", terms[^1]);
        command.Parameters.AddWithValue("$prefix", EscapeLike(terms[^1]) + "%");
        command.Parameters.AddWithValue("$limit", limit);
        return ReadSymbols(command);
    }

    /// <summary>Declarations named exactly <paramref name="symbol"/>; <c>Type.Member</c> narrows by container.</summary>
    public List<CodeSymbolInfo> FindDefinitions(string symbol, int limit)
    {
        var (container, name) = SplitQualified(symbol);
        if (name.Length == 0) return [];

        foreach (var collation in new[] { string.Empty, " COLLATE NOCASE" })
        {
            using var command = _connection.CreateCommand();
            command.CommandText =
                $"SELECT {SymbolColumns} FROM symbols s JOIN files f ON f.id = s.file_id WHERE s.name = $name{collation} " +
                (container is null ? string.Empty : "AND (s.container = $container OR s.container LIKE $containerSuffix ESCAPE '\\') ") +
                $"ORDER BY {KindRank}, f.path, s.start_line LIMIT $limit;";
            command.Parameters.AddWithValue("$name", name);
            command.Parameters.AddWithValue("$limit", limit);
            if (container is not null)
            {
                command.Parameters.AddWithValue("$container", container);
                command.Parameters.AddWithValue("$containerSuffix", "%." + EscapeLike(container));
            }

            var found = ReadSymbols(command);
            if (found.Count > 0) return found;
        }

        return [];
    }

    /// <summary>Places that call, reference, derive from or import the name (its own declarations are left out).</summary>
    public List<CodeReferenceInfo> FindReferences(string symbol, int limit)
    {
        var (_, name) = SplitQualified(symbol);
        if (name.Length == 0) return [];

        using var command = _connection.CreateCommand();
        command.CommandText =
            "SELECT f.path, e.line, e.kind, e.target, e.source FROM edges e JOIN files f ON f.id = e.file_id " +
            $"WHERE e.target = $name AND e.kind <> $defines ORDER BY {EdgeRank}, f.path, e.line LIMIT $limit;";
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$defines", CodeEdgeKinds.Defines);
        command.Parameters.AddWithValue("$limit", limit);
        return ReadReferences(command);
    }

    public List<CodeSymbolInfo> GetFileOutline(string path, int limit)
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            $"SELECT {SymbolColumns} FROM symbols s JOIN files f ON f.id = s.file_id WHERE f.path = $path " +
            "ORDER BY s.start_line, s.id LIMIT $limit;";
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$limit", limit);
        return ReadSymbols(command);
    }

    public bool ContainsFile(string path)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM files WHERE path = $path);";
        command.Parameters.AddWithValue("$path", path);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
    }

    /// <summary>One entry per depending file: the import of the file when there is one, else its first use of a symbol.</summary>
    public List<CodeReferenceInfo> GetDependents(string path, int limit)
    {
        using var command = _connection.CreateCommand();
        var keys = ImportPaths.KeysAnsweredBy(path);
        var keyParameters = new List<string>();
        for (int i = 0; i < keys.Count; i++)
        {
            keyParameters.Add($"$key{i}");
            command.Parameters.AddWithValue($"$key{i}", keys[i]);
        }

        var byImport = keyParameters.Count == 0 ? "0" : $"e.target_path IN ({string.Join(", ", keyParameters)})";
        command.CommandText =
            "SELECT f.path, e.line, e.kind, e.target, e.source FROM edges e JOIN files f ON f.id = e.file_id " +
            $"WHERE f.path <> $path AND e.kind <> $defines AND ({byImport} OR (e.kind <> $imports AND e.target IN (" +
            "SELECT s.name FROM symbols s JOIN files sf ON sf.id = s.file_id WHERE sf.path = $path AND s.container IS NULL))) " +
            "ORDER BY f.path, (e.kind = $imports) DESC, e.line LIMIT 5000;";
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$defines", CodeEdgeKinds.Defines);
        command.Parameters.AddWithValue("$imports", CodeEdgeKinds.Imports);

        var perFile = new List<CodeReferenceInfo>();
        string? lastPath = null;
        foreach (var reference in ReadReferences(command))
        {
            if (reference.Path == lastPath) continue;
            lastPath = reference.Path;
            perFile.Add(reference);
            if (perFile.Count >= limit) break;
        }

        return perFile;
    }

    /// <summary>Most depended-on files first, ties by path, each with its top-level symbols in source order.</summary>
    public List<CodeMapFile> GetMap(int maxFiles, int maxSymbolsPerFile)
    {
        var files = new List<(long Id, string Path, int Degree)>();
        using (var command = _connection.CreateCommand())
        {
            command.CommandText =
                "SELECT f.id, f.path, f.degree FROM files f WHERE EXISTS(SELECT 1 FROM symbols s WHERE s.file_id = f.id) " +
                "ORDER BY f.degree DESC, f.path COLLATE BINARY ASC LIMIT $limit;";
            command.Parameters.AddWithValue("$limit", maxFiles);
            using var reader = command.ExecuteReader();
            while (reader.Read()) files.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2)));
        }

        var map = new List<CodeMapFile>(files.Count);
        foreach (var (id, path, degree) in files)
        {
            using var command = _connection.CreateCommand();
            command.CommandText =
                "SELECT name FROM symbols WHERE file_id = $file AND container IS NULL ORDER BY start_line, id LIMIT $limit;";
            command.Parameters.AddWithValue("$file", id);
            command.Parameters.AddWithValue("$limit", maxSymbolsPerFile);
            var names = new List<string>();
            using var reader = command.ExecuteReader();
            while (reader.Read()) names.Add(reader.GetString(0));
            map.Add(new CodeMapFile(path, degree, names));
        }

        return map;
    }

    private static (string? Container, string Name) SplitQualified(string symbol)
    {
        symbol = symbol.Trim().TrimEnd('(', ')');
        int cut = symbol.LastIndexOfAny(['.', ':']);
        if (cut < 0) return (null, symbol);
        var container = symbol[..cut].TrimEnd(':', '.');
        return (container.Length == 0 ? null : container, symbol[(cut + 1)..]);
    }

    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static List<CodeSymbolInfo> ReadSymbols(SqliteCommand command)
    {
        var result = new List<CodeSymbolInfo>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new CodeSymbolInfo(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetInt32(4),
                reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        }

        return result;
    }

    private static List<CodeReferenceInfo> ReadReferences(SqliteCommand command)
    {
        var result = new List<CodeReferenceInfo>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new CodeReferenceInfo(
                reader.GetString(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        }

        return result;
    }
}
