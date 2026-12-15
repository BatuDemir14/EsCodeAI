using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Chat sessions and their messages (chat_sessions, chat_messages).</summary>
public sealed class ChatSessionRepository : IChatRepository
{
    private const string Columns = "id, workspace_path, title, active_mode_id, provider_id, model_id, created_at, updated_at, workspace_id, permission_mode, pinned, forked_from_session_id";
    // Pinned sessions first (issue #60), then the most recently active ones.
    private const string HistoryOrder = "ORDER BY pinned DESC, updated_at DESC LIMIT 50";

    private readonly SqliteConnectionFactory _db;

    public ChatSessionRepository(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public Task<List<ChatSession>> GetSessionsAsync(string? workspacePath = null, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        if (!string.IsNullOrWhiteSpace(workspacePath))
        {
            cmd.CommandText = $"SELECT {Columns} FROM chat_sessions WHERE workspace_path = $ws OR workspace_path = '' {HistoryOrder};";
            cmd.Parameters.AddWithValue("$ws", workspacePath);
        }
        else
        {
            cmd.CommandText = $"SELECT {Columns} FROM chat_sessions {HistoryOrder};";
        }

        return Task.FromResult(ReadSessions(cmd));
    }

    public Task<List<ChatSession>> GetSessionsForWorkspaceAsync(string workspaceId, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        // Sessions never bound to a folder are shown everywhere, as the path filter does.
        cmd.CommandText = $"SELECT {Columns} FROM chat_sessions WHERE workspace_id = $wid OR (workspace_id IS NULL AND workspace_path = '') {HistoryOrder};";
        cmd.Parameters.AddWithValue("$wid", workspaceId);
        return Task.FromResult(ReadSessions(cmd));
    }

    private static List<ChatSession> ReadSessions(SqliteCommand cmd)
    {
        using var reader = cmd.ExecuteReader();
        var list = new List<ChatSession>();
        while (reader.Read())
        {
            list.Add(ReadSession(reader));
        }
        return list;
    }

    private static ChatSession ReadSession(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        WorkspacePath = reader.GetString(1),
        Title = reader.GetString(2),
        ActiveModeId = reader.GetString(3),
        ProviderId = reader.IsDBNull(4) ? null : reader.GetString(4),
        ModelId = reader.IsDBNull(5) ? null : reader.GetString(5),
        CreatedAtUtc = DateTime.Parse(reader.GetString(6)).ToUniversalTime(),
        UpdatedAtUtc = DateTime.Parse(reader.GetString(7)).ToUniversalTime(),
        WorkspaceId = reader.IsDBNull(8) ? null : reader.GetString(8),
        PermissionMode = reader.IsDBNull(9) ? null : PermissionModes.Parse(reader.GetString(9)),
        IsPinned = reader.GetInt64(10) != 0,
        ForkedFromSessionId = reader.IsDBNull(11) ? null : reader.GetString(11)
    };

    public Task<ChatSession?> GetSessionAsync(string sessionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return Task.FromResult<ChatSession?>(null);
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM chat_sessions WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", sessionId);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return Task.FromResult<ChatSession?>(null);

        var session = ReadSession(reader);
        reader.Close();

        using var msgCmd = conn.CreateCommand();
        msgCmd.CommandText = "SELECT json_value FROM chat_messages WHERE session_id = $sid ORDER BY created_at ASC;";
        msgCmd.Parameters.AddWithValue("$sid", sessionId);
        using var msgReader = msgCmd.ExecuteReader();
        while (msgReader.Read())
        {
            var m = JsonSerializer.Deserialize<ChatMessage>(msgReader.GetString(0), SqliteJson.Options);
            if (m is not null) session.Messages.Add(m);
        }

        return Task.FromResult<ChatSession?>(session);
    }

    public Task<ChatSession> CreateOrUpdateSessionAsync(ChatSession session, CancellationToken ct = default)
    {
        session.UpdatedAtUtc = DateTime.UtcNow;
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO chat_sessions (id, workspace_path, title, active_mode_id, provider_id, model_id, created_at, updated_at, workspace_id, permission_mode, forked_from_session_id)
            VALUES ($id, $ws, $title, $mode, $prov, $model, $created, $updated, $wid, $perm, $forked)
            ON CONFLICT(id) DO UPDATE SET
                workspace_path = $ws,
                workspace_id = $wid,
                title = $title,
                active_mode_id = $mode,
                permission_mode = $perm,
                provider_id = $prov,
                model_id = $model,
                updated_at = $updated;
            """;
        cmd.Parameters.AddWithValue("$id", session.Id);
        cmd.Parameters.AddWithValue("$ws", session.WorkspacePath ?? string.Empty);
        cmd.Parameters.AddWithValue("$wid", (object?)session.WorkspaceId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$title", session.Title);
        cmd.Parameters.AddWithValue("$mode", session.ActiveModeId);
        cmd.Parameters.AddWithValue("$perm", (object?)PermissionModes.Parse(session.PermissionMode) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$prov", (object?)session.ProviderId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$model", (object?)session.ModelId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created", session.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$updated", session.UpdatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$forked", (object?)session.ForkedFromSessionId ?? DBNull.Value);
        cmd.ExecuteNonQuery();
        return Task.FromResult(session);
    }

    public Task<bool> RenameSessionAsync(string sessionId, string title, CancellationToken ct = default) =>
        Task.FromResult(UpdateColumn(sessionId, "title", title));

    public Task<bool> SetPinnedAsync(string sessionId, bool pinned, CancellationToken ct = default) =>
        Task.FromResult(UpdateColumn(sessionId, "pinned", pinned ? 1 : 0));

    /// <summary>Changes one metadata column; updated_at is deliberately left alone so the history order stays.</summary>
    private bool UpdateColumn(string sessionId, string column, object value)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"UPDATE chat_sessions SET {column} = $value WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", sessionId);
        cmd.Parameters.AddWithValue("$value", value);
        return cmd.ExecuteNonQuery() > 0;
    }

    public Task CreateForkAsync(ChatSession fork, IReadOnlyCollection<ChatMessage> messages, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var tx = conn.BeginTransaction();
        using (var insert = conn.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO chat_sessions (id, workspace_path, title, active_mode_id, provider_id, model_id, created_at, updated_at, workspace_id, permission_mode, pinned, forked_from_session_id)
                VALUES ($id, $ws, $title, $mode, $prov, $model, $created, $updated, $wid, $perm, 0, $forked);
                """;
            insert.Parameters.AddWithValue("$id", fork.Id);
            insert.Parameters.AddWithValue("$ws", fork.WorkspacePath ?? string.Empty);
            insert.Parameters.AddWithValue("$wid", (object?)fork.WorkspaceId ?? DBNull.Value);
            insert.Parameters.AddWithValue("$title", fork.Title);
            insert.Parameters.AddWithValue("$mode", fork.ActiveModeId);
            insert.Parameters.AddWithValue("$perm", (object?)PermissionModes.Parse(fork.PermissionMode) ?? DBNull.Value);
            insert.Parameters.AddWithValue("$prov", (object?)fork.ProviderId ?? DBNull.Value);
            insert.Parameters.AddWithValue("$model", (object?)fork.ModelId ?? DBNull.Value);
            insert.Parameters.AddWithValue("$created", fork.CreatedAtUtc.ToString("O"));
            insert.Parameters.AddWithValue("$updated", fork.UpdatedAtUtc.ToString("O"));
            insert.Parameters.AddWithValue("$forked", (object?)fork.ForkedFromSessionId ?? DBNull.Value);
            insert.ExecuteNonQuery();
        }

        foreach (var message in messages)
        {
            using var add = conn.CreateCommand();
            add.Transaction = tx;
            add.CommandText = "INSERT INTO chat_messages (id, session_id, json_value, created_at) VALUES ($id, $sid, $json, $created);";
            add.Parameters.AddWithValue("$id", message.Id);
            add.Parameters.AddWithValue("$sid", fork.Id);
            add.Parameters.AddWithValue("$json", JsonSerializer.Serialize(message, SqliteJson.Options));
            add.Parameters.AddWithValue("$created", message.CreatedAtUtc.ToString("O"));
            add.ExecuteNonQuery();
        }

        tx.Commit();
        return Task.CompletedTask;
    }

    public Task<bool> SetPermissionModeAsync(string sessionId, string? permissionMode, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE chat_sessions SET permission_mode = $perm WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", sessionId);
        cmd.Parameters.AddWithValue("$perm", (object?)PermissionModes.Parse(permissionMode) ?? DBNull.Value);
        return Task.FromResult(cmd.ExecuteNonQuery() > 0);
    }

    public Task AppendMessageAsync(ChatMessage message, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO chat_messages (id, session_id, json_value, created_at)
            VALUES ($id, $sid, $json, $created);
            UPDATE chat_sessions SET updated_at = $created WHERE id = $sid;
            """;
        cmd.Parameters.AddWithValue("$id", message.Id);
        cmd.Parameters.AddWithValue("$sid", message.SessionId);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(message, SqliteJson.Options));
        cmd.Parameters.AddWithValue("$created", message.CreatedAtUtc.ToString("O"));
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    public Task ApplyCompactionAsync(ChatMessage summary, IReadOnlyCollection<ChatMessage> compactedMessages, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var tx = conn.BeginTransaction();

        foreach (var message in compactedMessages)
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = "UPDATE chat_messages SET json_value = $json WHERE id = $id AND session_id = $sid;";
            update.Parameters.AddWithValue("$id", message.Id);
            update.Parameters.AddWithValue("$sid", summary.SessionId);
            update.Parameters.AddWithValue("$json", JsonSerializer.Serialize(message, SqliteJson.Options));
            update.ExecuteNonQuery();
        }

        using (var insert = conn.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO chat_messages (id, session_id, json_value, created_at)
                VALUES ($id, $sid, $json, $created);
                """;
            insert.Parameters.AddWithValue("$id", summary.Id);
            insert.Parameters.AddWithValue("$sid", summary.SessionId);
            insert.Parameters.AddWithValue("$json", JsonSerializer.Serialize(summary, SqliteJson.Options));
            insert.Parameters.AddWithValue("$created", summary.CreatedAtUtc.ToString("O"));
            insert.ExecuteNonQuery();
        }

        tx.Commit();
        return Task.CompletedTask;
    }

    public Task ApplyRewindAsync(
        string sessionId,
        IReadOnlyCollection<string> deletedMessageIds,
        IReadOnlyCollection<ChatMessage> updatedMessages,
        CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var tx = conn.BeginTransaction();

        foreach (var id in deletedMessageIds)
        {
            using var delete = conn.CreateCommand();
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM chat_messages WHERE id = $id AND session_id = $sid;";
            delete.Parameters.AddWithValue("$id", id);
            delete.Parameters.AddWithValue("$sid", sessionId);
            delete.ExecuteNonQuery();
        }

        foreach (var message in updatedMessages)
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = "UPDATE chat_messages SET json_value = $json WHERE id = $id AND session_id = $sid;";
            update.Parameters.AddWithValue("$id", message.Id);
            update.Parameters.AddWithValue("$sid", sessionId);
            update.Parameters.AddWithValue("$json", JsonSerializer.Serialize(message, SqliteJson.Options));
            update.ExecuteNonQuery();
        }

        tx.Commit();
        return Task.CompletedTask;
    }

    public Task DeleteSessionAsync(string sessionId, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            DELETE FROM chat_messages WHERE session_id = $id;
            DELETE FROM chat_sessions WHERE id = $id;
            DELETE FROM turn_trace_requests WHERE trace_id IN (SELECT id FROM turn_traces WHERE session_id = $id);
            DELETE FROM turn_traces WHERE session_id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", sessionId);
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }
}
