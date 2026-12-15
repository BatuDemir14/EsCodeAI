using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Shared helpers for tables that store one JSON document per row.</summary>
internal static class SqliteJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public static void UpsertRow<T>(SqliteConnection conn, string table, string id, T entity, bool hasTimestamp)
    {
        using var cmd = conn.CreateCommand();
        var json = JsonSerializer.Serialize(entity, Options);
        if (hasTimestamp)
        {
            cmd.CommandText = $"INSERT INTO {table} (id, json_value, updated_at) VALUES ($id, $json, $ts) ON CONFLICT(id) DO UPDATE SET json_value = $json, updated_at = $ts;";
            cmd.Parameters.AddWithValue("$ts", DateTime.UtcNow.ToString("O"));
        }
        else
        {
            cmd.CommandText = $"INSERT INTO {table} (id, json_value) VALUES ($id, $json) ON CONFLICT(id) DO UPDATE SET json_value = $json;";
        }
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$json", json);
        cmd.ExecuteNonQuery();
    }

    public static Task<List<T>> ReadTableAsync<T>(SqliteConnectionFactory db, string table)
    {
        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT json_value FROM {table};";
        using var reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
        {
            var item = JsonSerializer.Deserialize<T>(reader.GetString(0), Options);
            if (item is not null) list.Add(item);
        }
        return Task.FromResult(list);
    }

    public static Task DeleteRowAsync(SqliteConnectionFactory db, string table, string id)
    {
        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"DELETE FROM {table} WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }
}
