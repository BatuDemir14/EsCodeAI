using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using WorkspaceModel = EsCode.Domain.Entities.Workspace;

namespace EsCode.Infrastructure.Persistence;

/// <summary>
/// Migration 2: multi-root workspaces. Adds <c>workspaces</c>, <c>workspace_roots</c> and
/// <c>chat_sessions.workspace_id</c>, then turns every folder the installation already knows (the active
/// workspace path and the folder of each chat session) into a single-root workspace and binds the sessions.
/// </summary>
internal static class WorkspaceSchemaMigration
{
    public const string Sql = """
        CREATE TABLE workspaces (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE TABLE workspace_roots (
            id TEXT PRIMARY KEY,
            workspace_id TEXT NOT NULL,
            name TEXT NOT NULL,
            path TEXT NOT NULL,
            position INTEGER NOT NULL
        );
        CREATE UNIQUE INDEX idx_workspace_roots_name ON workspace_roots(workspace_id, name COLLATE NOCASE);
        CREATE INDEX idx_workspace_roots_workspace ON workspace_roots(workspace_id, position);
        ALTER TABLE chat_sessions ADD COLUMN workspace_id TEXT;
        CREATE INDEX idx_chat_sessions_workspace ON chat_sessions(workspace_id, updated_at DESC);
        """;

    public static void MigrateData(SqliteConnection conn, SqliteTransaction tx)
    {
        var workspaceIdByFolder = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string EnsureWorkspace(string folder)
        {
            var key = FolderKey(folder);
            if (workspaceIdByFolder.TryGetValue(key, out var existing)) return existing;

            var workspace = WorkspaceModel.SingleRoot(key);
            WorkspaceRows.Insert(conn, tx, workspace);
            workspaceIdByFolder[key] = workspace.Id;
            return workspace.Id;
        }

        var settingsJson = ReadSettingsJson(conn, tx);
        var activePath = ReadString(settingsJson, "activeWorkspacePath");
        if (!string.IsNullOrWhiteSpace(activePath))
        {
            settingsJson!["activeWorkspaceId"] = EnsureWorkspace(activePath);
            WriteSettingsJson(conn, tx, settingsJson);
        }

        foreach (var sessionFolder in ReadSessionFolders(conn, tx))
        {
            var workspaceId = EnsureWorkspace(sessionFolder);
            using var bind = conn.CreateCommand();
            bind.Transaction = tx;
            bind.CommandText = "UPDATE chat_sessions SET workspace_id = $wid WHERE workspace_path = $path;";
            bind.Parameters.AddWithValue("$wid", workspaceId);
            bind.Parameters.AddWithValue("$path", sessionFolder);
            bind.ExecuteNonQuery();
        }
    }

    /// <summary>The stored folder without trailing separators, so <c>/a/b</c> and <c>/a/b/</c> share one workspace.</summary>
    internal static string FolderKey(string folder)
    {
        var trimmed = folder.Trim().TrimEnd('/', '\\');
        return trimmed.Length == 0 || trimmed.EndsWith(':') ? folder.Trim() : trimmed;
    }

    private static List<string> ReadSessionFolders(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT DISTINCT workspace_path FROM chat_sessions WHERE TRIM(workspace_path) <> '' ORDER BY workspace_path;";
        using var reader = cmd.ExecuteReader();
        var folders = new List<string>();
        while (reader.Read()) folders.Add(reader.GetString(0));
        return folders;
    }

    private static JsonObject? ReadSettingsJson(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT json_value FROM kv_store WHERE key = 'app_settings';";
        if (cmd.ExecuteScalar() is not string raw || string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            return JsonNode.Parse(raw) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static string? ReadString(JsonObject? json, string name)
    {
        if (json is null) return null;
        foreach (var (key, value) in json)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase) &&
                value is JsonValue v && v.TryGetValue<string>(out var text))
            {
                return text;
            }
        }
        return null;
    }

    private static void WriteSettingsJson(SqliteConnection conn, SqliteTransaction tx, JsonObject json)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE kv_store SET json_value = $json WHERE key = 'app_settings';";
        cmd.Parameters.AddWithValue("$json", json.ToJsonString());
        cmd.ExecuteNonQuery();
    }
}
