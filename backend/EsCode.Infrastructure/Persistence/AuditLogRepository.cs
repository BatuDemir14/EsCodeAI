using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Append-only audit trail of tool and settings activity (audit_logs).</summary>
public sealed class AuditLogRepository : IAuditRepository
{
    private readonly SqliteConnectionFactory _db;

    public AuditLogRepository(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public Task LogAsync(AuditLogEntry entry, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO audit_logs (id, timestamp_utc, json_value) VALUES ($id, $ts, $json);";
        cmd.Parameters.AddWithValue("$id", entry.Id);
        cmd.Parameters.AddWithValue("$ts", entry.TimestampUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(entry, SqliteJson.Options));
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    public Task<List<AuditLogEntry>> GetRecentLogsAsync(int limit = 100, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM audit_logs ORDER BY timestamp_utc DESC LIMIT $lim;";
        cmd.Parameters.AddWithValue("$lim", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<AuditLogEntry>();
        while (reader.Read())
        {
            var e = JsonSerializer.Deserialize<AuditLogEntry>(reader.GetString(0), SqliteJson.Options);
            if (e is not null) list.Add(e);
        }
        return Task.FromResult(list);
    }
}
