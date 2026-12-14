using System.Globalization;
using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models.Observability;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Turn traces (turn_traces) and the opt-in full request texts (turn_trace_requests), migration 5.</summary>
public sealed class TurnTraceRepository : ITurnTraceRepository
{
    private readonly SqliteConnectionFactory _db;

    public TurnTraceRepository(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public Task SaveAsync(TurnTraceRecord trace, IReadOnlyList<TraceRequestText> requestTexts, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(trace, SqliteJson.Options);
        using var conn = _db.OpenConnection();
        using var tx = conn.BeginTransaction();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO turn_traces (id, session_id, user_message_id, assistant_message_id, started_at, size_bytes, json_value)
                VALUES ($id, $session, $user, $assistant, $started, $size, $json)
                ON CONFLICT(id) DO UPDATE SET assistant_message_id = $assistant, size_bytes = $size, json_value = $json;
                """;
            cmd.Parameters.AddWithValue("$id", trace.Id);
            cmd.Parameters.AddWithValue("$session", trace.SessionId);
            cmd.Parameters.AddWithValue("$user", trace.UserMessageId);
            cmd.Parameters.AddWithValue("$assistant", (object?)trace.AssistantMessageId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$started", Timestamp(trace.StartedAtUtc));
            cmd.Parameters.AddWithValue("$size", Encoding.UTF8.GetByteCount(json));
            cmd.Parameters.AddWithValue("$json", json);
            cmd.ExecuteNonQuery();
        }

        foreach (var request in requestTexts)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO turn_trace_requests (trace_id, call_index, size_bytes, request_text)
                VALUES ($trace, $index, $size, $text)
                ON CONFLICT(trace_id, call_index) DO UPDATE SET size_bytes = $size, request_text = $text;
                """;
            cmd.Parameters.AddWithValue("$trace", trace.Id);
            cmd.Parameters.AddWithValue("$index", request.CallIndex);
            cmd.Parameters.AddWithValue("$size", Encoding.UTF8.GetByteCount(request.Text));
            cmd.Parameters.AddWithValue("$text", request.Text);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return Task.CompletedTask;
    }

    public Task<TurnTraceRecord?> GetByMessageAsync(string messageId, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        // An assistant message names its own turn; a user message names the turn it started.
        cmd.CommandText = """
            SELECT json_value FROM turn_traces
            WHERE assistant_message_id = $id OR user_message_id = $id
            ORDER BY CASE WHEN assistant_message_id = $id THEN 0 ELSE 1 END, started_at DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", messageId);
        var json = cmd.ExecuteScalar() as string;
        return Task.FromResult(json is null ? null : JsonSerializer.Deserialize<TurnTraceRecord>(json, SqliteJson.Options));
    }

    public Task<List<TurnTraceRecord>> GetBySessionAsync(string sessionId, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM turn_traces WHERE session_id = $id ORDER BY started_at ASC;";
        cmd.Parameters.AddWithValue("$id", sessionId);
        using var reader = cmd.ExecuteReader();
        var list = new List<TurnTraceRecord>();
        while (reader.Read())
        {
            var trace = JsonSerializer.Deserialize<TurnTraceRecord>(reader.GetString(0), SqliteJson.Options);
            if (trace is not null) list.Add(trace);
        }
        return Task.FromResult(list);
    }

    public Task<List<TraceRequestText>> GetRequestTextsAsync(string traceId, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT call_index, request_text FROM turn_trace_requests WHERE trace_id = $id ORDER BY call_index;";
        cmd.Parameters.AddWithValue("$id", traceId);
        using var reader = cmd.ExecuteReader();
        var list = new List<TraceRequestText>();
        while (reader.Read()) list.Add(new TraceRequestText(traceId, reader.GetInt32(0), reader.GetString(1)));
        return Task.FromResult(list);
    }

    public Task DeleteForSessionAsync(string sessionId, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            DELETE FROM turn_trace_requests WHERE trace_id IN (SELECT id FROM turn_traces WHERE session_id = $id);
            DELETE FROM turn_traces WHERE session_id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", sessionId);
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    public Task<int> PruneAsync(int retentionDays, long maxBytes, DateTime nowUtc, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        var expired = new List<string>();
        var kept = new List<(string Id, long Size)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT t.id, t.started_at, t.size_bytes + COALESCE((SELECT SUM(r.size_bytes) FROM turn_trace_requests r WHERE r.trace_id = t.id), 0)
                FROM turn_traces t ORDER BY t.started_at DESC;
                """;
            var cutoff = Timestamp(nowUtc.AddDays(-Math.Max(1, retentionDays)));
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (string.CompareOrdinal(reader.GetString(1), cutoff) < 0) expired.Add(reader.GetString(0));
                else kept.Add((reader.GetString(0), reader.GetInt64(2)));
            }
        }

        // Newest first: everything past the cap goes, oldest first.
        long total = 0;
        foreach (var (id, size) in kept)
        {
            total += size;
            if (total > maxBytes) expired.Add(id);
        }
        if (expired.Count == 0) return Task.FromResult(0);

        using var tx = conn.BeginTransaction();
        foreach (var id in expired)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM turn_trace_requests WHERE trace_id = $id; DELETE FROM turn_traces WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return Task.FromResult(expired.Count);
    }

    public Task<long> GetStoredBytesAsync(CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE((SELECT SUM(size_bytes) FROM turn_traces), 0) + COALESCE((SELECT SUM(size_bytes) FROM turn_trace_requests), 0);";
        return Task.FromResult(Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
    }

    private static string Timestamp(DateTime utc) =>
        utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
}
