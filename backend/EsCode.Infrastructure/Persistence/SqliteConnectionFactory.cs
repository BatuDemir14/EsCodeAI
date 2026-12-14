using EsCode.Application.Interfaces;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Resolves the database location and opens pooled SQLite connections.</summary>
public sealed class SqliteConnectionFactory
{
    private readonly string _connectionString;

    public string DatabasePath { get; }

    /// <param name="customDatabasePath">An explicit database file; wins over <paramref name="paths"/>.</param>
    /// <param name="paths">Where application data lives; from the environment when omitted.</param>
    public SqliteConnectionFactory(string? customDatabasePath = null, IAppDataPaths? paths = null)
    {
        if (!string.IsNullOrWhiteSpace(customDatabasePath))
        {
            DatabasePath = customDatabasePath;
        }
        else
        {
            var appData = (paths ?? AppDataPaths.FromEnvironment()).EnsureDataRoot();
            DatabasePath = Path.Combine(appData, "escode_state.db");
        }

        var dir = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true
        }.ToString();
    }

    public SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    /// <summary>Creates the factory, applies pending schema migrations and seeds defaults on first run.</summary>
    public static SqliteConnectionFactory CreateInitialized(string? customDatabasePath = null, IAppDataPaths? paths = null)
    {
        var factory = new SqliteConnectionFactory(customDatabasePath, paths);
        new SchemaMigrator(factory).Migrate();
        new DefaultDataSeeder(factory).SeedIfEmpty();
        return factory;
    }
}
