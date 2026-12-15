using System.Security.Cryptography;
using System.Text;
using EsCode.Application.Interfaces;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.CodeIndex;

/// <summary>
/// The SQLite file of one workspace root: <c>&lt;data&gt;/index/&lt;hash of the real root path&gt;.db</c>.
/// Connections are not pooled, so the file can be deleted as soon as the last one is closed (Windows keeps
/// pooled files locked).
/// </summary>
internal sealed class CodeIndexDatabase
{
    public const int SchemaVersion = 1;

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS files(
            id INTEGER PRIMARY KEY,
            path TEXT NOT NULL UNIQUE,
            hash TEXT NOT NULL,
            lang TEXT NOT NULL,
            mtime INTEGER NOT NULL,
            size INTEGER NOT NULL,
            degree INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS symbols(
            id INTEGER PRIMARY KEY,
            file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE,
            name TEXT NOT NULL,
            kind TEXT NOT NULL,
            container TEXT,
            start_line INTEGER NOT NULL,
            end_line INTEGER NOT NULL,
            signature TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_symbols_name ON symbols(name);
        CREATE INDEX IF NOT EXISTS ix_symbols_file ON symbols(file_id);
        CREATE TABLE IF NOT EXISTS edges(
            id INTEGER PRIMARY KEY,
            file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE,
            kind TEXT NOT NULL,
            source TEXT,
            target TEXT NOT NULL,
            target_path TEXT,
            line INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_edges_target ON edges(target);
        CREATE INDEX IF NOT EXISTS ix_edges_file ON edges(file_id);
        CREATE INDEX IF NOT EXISTS ix_edges_target_path ON edges(target_path);
        """;

    private readonly IAppDataPaths _paths;
    private readonly string _connectionString;

    public CodeIndexDatabase(IAppDataPaths paths, string realRoot)
    {
        _paths = paths;
        RealRoot = realRoot;
        DatabasePath = Path.Combine(paths.IndexDirectory, FileNameFor(realRoot));
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            ForeignKeys = true
        }.ToString();
    }

    public string RealRoot { get; }

    public string DatabasePath { get; }

    public bool Exists => File.Exists(DatabasePath);

    /// <summary>
    /// The file name for a root. Paths are compared the way the file system compares them, so the same
    /// folder always maps to the same index.
    /// </summary>
    public static string FileNameFor(string realRoot)
    {
        var normalized = realRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!OperatingSystem.IsLinux()) normalized = normalized.ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash, 0, 16).ToLowerInvariant() + ".db";
    }

    /// <summary>Opens the index, creating the file and the schema when missing.</summary>
    public SqliteConnection OpenOrCreate()
    {
        _paths.EnsureIndexDirectory();
        var connection = Open();
        try
        {
            Execute(connection, "PRAGMA journal_mode=WAL;");
            Execute(connection, Schema);
            using var meta = connection.CreateCommand();
            meta.CommandText =
                "INSERT INTO meta(key, value) VALUES('schema_version', $version), ('root_path', $root) " +
                "ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
            meta.Parameters.AddWithValue("$version", SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            meta.Parameters.AddWithValue("$root", RealRoot);
            meta.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>Opens an existing index. Callers check <see cref="Exists"/> first.</summary>
    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        Execute(connection, "PRAGMA busy_timeout=5000;");
        return connection;
    }

    public void Delete()
    {
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm", "-journal" })
        {
            var path = DatabasePath + suffix;
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
