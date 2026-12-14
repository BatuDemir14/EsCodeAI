using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>One numbered schema step: DDL, then an optional data step that runs in the same transaction.</summary>
internal sealed record SchemaMigration(string Sql, Action<SqliteConnection, SqliteTransaction>? MigrateData = null);
