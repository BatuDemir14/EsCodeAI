using System.Globalization;
using EsCode.Infrastructure.CodeIndex.Extraction;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>
/// The read queries of the graph over one root's index. Lists of names, ids and paths are passed as
/// parameters in chunks; nothing from the query text is ever part of the SQL.
/// </summary>
internal sealed class CodeGraphReader
{
    private const int ChunkSize = 400;

    private const string SymbolSelect =
        "SELECT f.id, f.path, f.lang, s.name, s.kind, s.start_line, s.end_line, s.container IS NULL " +
        "FROM symbols s JOIN files f ON f.id = s.file_id ";

    private const string EdgeSelect =
        "SELECT f.id, f.path, f.lang, e.kind, e.target, e.target_path, e.line FROM edges e JOIN files f ON f.id = e.file_id ";

    private readonly SqliteConnection _connection;

    public CodeGraphReader(SqliteConnection connection)
    {
        _connection = connection;
    }

    /// <summary>Escapes a text for use inside a <c>LIKE … ESCAPE '\'</c> pattern.</summary>
    public static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    /// <summary>Declarations whose name matches one of the LIKE patterns; top-level and short names first.</summary>
    public List<GraphSymbolRow> MatchSymbols(IReadOnlyList<string> likePatterns, int limit)
    {
        if (likePatterns.Count == 0) return [];
        using var command = _connection.CreateCommand();
        command.CommandText =
            $"{SymbolSelect}WHERE {AnyLike(command, "s.name", likePatterns)} " +
            "ORDER BY (s.container IS NULL) DESC, length(s.name), f.path, s.start_line, s.id LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        return ReadSymbols(command);
    }

    /// <summary>Files whose path matches one of the LIKE patterns; short paths first.</summary>
    public List<GraphFileRow> MatchFiles(IReadOnlyList<string> likePatterns, int limit)
    {
        if (likePatterns.Count == 0) return [];
        using var command = _connection.CreateCommand();
        command.CommandText =
            $"SELECT id, path, lang FROM files WHERE {AnyLike(command, "path", likePatterns)} ORDER BY length(path), path LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        return ReadFiles(command);
    }

    public List<GraphFileRow> FilesByPath(IReadOnlyCollection<string> paths) =>
        InChunks(paths, (command, list) =>
        {
            command.CommandText = $"SELECT id, path, lang FROM files WHERE path IN ({list}) ORDER BY path;";
            return ReadFiles(command);
        });

    /// <summary>Files that are <paramref name="suffix"/> or end with <c>/suffix</c>; the one closest to the root first.</summary>
    public List<GraphFileRow> FilesBySuffix(string suffix, int limit)
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            "SELECT id, path, lang FROM files WHERE path = $path OR path LIKE $suffix ESCAPE '\\' ORDER BY length(path), path LIMIT $limit;";
        command.Parameters.AddWithValue("$path", suffix);
        command.Parameters.AddWithValue("$suffix", "%/" + EscapeLike(suffix));
        command.Parameters.AddWithValue("$limit", limit);
        return ReadFiles(command);
    }

    public List<GraphSymbolRow> TopLevelSymbols(IReadOnlyCollection<long> fileIds) =>
        InChunks(fileIds, (command, list) =>
        {
            command.CommandText = $"{SymbolSelect}WHERE s.file_id IN ({list}) AND s.container IS NULL ORDER BY s.file_id, s.start_line, s.id;";
            return ReadSymbols(command);
        });

    /// <summary>Top-level declarations with one of the given names.</summary>
    public List<GraphSymbolRow> Definers(IReadOnlyCollection<string> names) =>
        InChunks(names, (command, list) =>
        {
            command.CommandText = $"{SymbolSelect}WHERE s.name IN ({list}) AND s.container IS NULL ORDER BY f.path, s.start_line, s.id;";
            return ReadSymbols(command);
        });

    /// <summary>Every edge that starts in one of the files, except the declarations themselves.</summary>
    public List<GraphEdgeRow> OutgoingEdges(IReadOnlyCollection<long> fileIds) =>
        InChunks(fileIds, (command, list) =>
        {
            command.CommandText = $"{EdgeSelect}WHERE e.file_id IN ({list}) AND e.kind <> $defines ORDER BY e.file_id, e.line, e.id;";
            command.Parameters.AddWithValue("$defines", CodeEdgeKinds.Defines);
            return ReadEdges(command);
        });

    /// <summary>Uses (calls, references, inheritance) of one of the names, at most <paramref name="limit"/> per chunk of names.</summary>
    public List<GraphEdgeRow> EdgesTargeting(IReadOnlyCollection<string> names, int limit) =>
        InChunks(names, (command, list) =>
        {
            command.CommandText =
                $"{EdgeSelect}WHERE e.target IN ({list}) AND e.kind <> $defines AND e.kind <> $imports ORDER BY f.path, e.line, e.id LIMIT $limit;";
            command.Parameters.AddWithValue("$defines", CodeEdgeKinds.Defines);
            command.Parameters.AddWithValue("$imports", CodeEdgeKinds.Imports);
            command.Parameters.AddWithValue("$limit", limit);
            return ReadEdges(command);
        });

    /// <summary>Imports stored under one of the keys (see <see cref="ImportPaths"/>).</summary>
    public List<GraphEdgeRow> ImportsByKey(IReadOnlyCollection<string> keys) =>
        InChunks(keys, (command, list) =>
        {
            command.CommandText = $"{EdgeSelect}WHERE e.kind = $imports AND e.target_path IN ({list}) ORDER BY f.path, e.line, e.id;";
            command.Parameters.AddWithValue("$imports", CodeEdgeKinds.Imports);
            return ReadEdges(command);
        });

    /// <summary>Relative imports that leave this root (<c>../…</c> with no key): they may name a file of another root.</summary>
    public List<GraphEdgeRow> RelativeImportsLeavingRoot()
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            $"{EdgeSelect}WHERE e.kind = $imports AND e.target_path IS NULL AND e.target LIKE '../%' ORDER BY f.path, e.line, e.id LIMIT 20000;";
        command.Parameters.AddWithValue("$imports", CodeEdgeKinds.Imports);
        return ReadEdges(command);
    }

    /// <summary>Imports of exactly these specifiers that name no file of this root (package imports).</summary>
    public List<GraphEdgeRow> UnresolvedImportsOf(IReadOnlyCollection<string> specifiers) =>
        InChunks(specifiers, (command, list) =>
        {
            command.CommandText =
                $"{EdgeSelect}WHERE e.target IN ({list}) AND e.kind = $imports AND e.target_path IS NULL ORDER BY f.path, e.line, e.id;";
            command.Parameters.AddWithValue("$imports", CodeEdgeKinds.Imports);
            return ReadEdges(command);
        });

    private static string AnyLike(SqliteCommand command, string column, IReadOnlyList<string> patterns)
    {
        var conditions = new List<string>(patterns.Count);
        for (int i = 0; i < patterns.Count; i++)
        {
            conditions.Add($"{column} LIKE $like{i} ESCAPE '\\'");
            command.Parameters.AddWithValue($"$like{i}", patterns[i]);
        }

        return "(" + string.Join(" OR ", conditions) + ")";
    }

    /// <summary>Runs the query once per chunk of values, bound as <c>$v0, $v1, …</c>.</summary>
    private List<TRow> InChunks<TValue, TRow>(IReadOnlyCollection<TValue> values, Func<SqliteCommand, string, List<TRow>> run)
        where TValue : notnull
    {
        var rows = new List<TRow>();
        foreach (var chunk in values.Chunk(ChunkSize))
        {
            using var command = _connection.CreateCommand();
            var names = new string[chunk.Length];
            for (int i = 0; i < chunk.Length; i++)
            {
                names[i] = "$v" + i.ToString(CultureInfo.InvariantCulture);
                command.Parameters.AddWithValue(names[i], chunk[i]);
            }

            rows.AddRange(run(command, string.Join(", ", names)));
        }

        return rows;
    }

    private static List<GraphSymbolRow> ReadSymbols(SqliteCommand command)
    {
        var rows = new List<GraphSymbolRow>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new GraphSymbolRow(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt32(5),
                reader.GetInt32(6),
                reader.GetInt64(7) == 1));
        }

        return rows;
    }

    private static List<GraphEdgeRow> ReadEdges(SqliteCommand command)
    {
        var rows = new List<GraphEdgeRow>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new GraphEdgeRow(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetInt32(6)));
        }

        return rows;
    }

    private static List<GraphFileRow> ReadFiles(SqliteCommand command)
    {
        var rows = new List<GraphFileRow>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) rows.Add(new GraphFileRow(reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
        return rows;
    }
}
