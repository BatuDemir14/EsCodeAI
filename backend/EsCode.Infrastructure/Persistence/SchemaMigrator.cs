using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>
/// Applies numbered schema migrations in order and records progress in SQLite's <c>user_version</c>.
/// Databases created before versioning report version 0; migration 1 is idempotent so they upgrade in place.
/// To change the schema, append a new entry to <see cref="Migrations"/>; never edit an existing one.
/// </summary>
public sealed class SchemaMigrator
{
    private readonly SqliteConnectionFactory _db;

    private static readonly SchemaMigration[] Migrations =
    [
        // 1: baseline schema
        new("""
            CREATE TABLE IF NOT EXISTS kv_store (
                key TEXT PRIMARY KEY,
                json_value TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS llm_providers (
                id TEXT PRIMARY KEY,
                json_value TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS custom_modes (
                id TEXT PRIMARY KEY,
                json_value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS chat_sessions (
                id TEXT PRIMARY KEY,
                workspace_path TEXT NOT NULL,
                title TEXT NOT NULL,
                active_mode_id TEXT NOT NULL,
                provider_id TEXT,
                model_id TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS chat_messages (
                id TEXT PRIMARY KEY,
                session_id TEXT NOT NULL,
                json_value TEXT NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_chat_messages_session ON chat_messages(session_id, created_at);
            CREATE TABLE IF NOT EXISTS agent_jobs (
                id TEXT PRIMARY KEY,
                started_at TEXT NOT NULL,
                json_value TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_agent_jobs_started ON agent_jobs(started_at DESC);
            CREATE TABLE IF NOT EXISTS pending_diffs (
                id TEXT PRIMARY KEY,
                workspace_path TEXT NOT NULL,
                relative_path TEXT NOT NULL,
                status INTEGER NOT NULL,
                json_value TEXT NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS rules (
                id TEXT PRIMARY KEY,
                json_value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS skills (
                id TEXT PRIMARY KEY,
                json_value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS mcp_servers (
                id TEXT PRIMARY KEY,
                json_value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS audit_logs (
                id TEXT PRIMARY KEY,
                timestamp_utc TEXT NOT NULL,
                json_value TEXT NOT NULL
            );
        """),

        // 2: multi-root workspaces; existing folders become single-root workspaces
        new(WorkspaceSchemaMigration.Sql, WorkspaceSchemaMigration.MigrateData),

        // 3: workspace checkpoints (snapshot data itself lives in shadow Git repositories on disk)
        new("""
            CREATE TABLE IF NOT EXISTS checkpoints (
                id TEXT PRIMARY KEY,
                session_id TEXT NOT NULL,
                message_id TEXT NOT NULL,
                workspace_id TEXT,
                kind TEXT NOT NULL,
                commit_hash TEXT NOT NULL,
                created_at TEXT NOT NULL,
                file_count INTEGER NOT NULL,
                roots_json TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_checkpoints_session ON checkpoints(session_id, created_at);
            CREATE INDEX IF NOT EXISTS idx_checkpoints_created ON checkpoints(created_at);
        """),

        // 4: MCP client: workspace server approvals; stored servers move to command + args array
        new(McpSchemaMigration.Sql, McpSchemaMigration.MigrateData),

        // 5: background jobs in worktrees (issue #18); existing jobs are not isolated
        new("""
            ALTER TABLE agent_jobs ADD COLUMN isolation TEXT NOT NULL DEFAULT 'none';
            CREATE INDEX IF NOT EXISTS idx_agent_jobs_isolation ON agent_jobs(isolation);
        """),

        // 6: turn traces (issue #59): one JSON document per turn, the opt-in full request texts apart from it
        new("""
            CREATE TABLE IF NOT EXISTS turn_traces (
                id TEXT PRIMARY KEY,
                session_id TEXT NOT NULL,
                user_message_id TEXT NOT NULL,
                assistant_message_id TEXT,
                started_at TEXT NOT NULL,
                size_bytes INTEGER NOT NULL,
                json_value TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_turn_traces_session ON turn_traces(session_id, started_at);
            CREATE INDEX IF NOT EXISTS idx_turn_traces_assistant ON turn_traces(assistant_message_id);
            CREATE INDEX IF NOT EXISTS idx_turn_traces_user ON turn_traces(user_message_id);
            CREATE INDEX IF NOT EXISTS idx_turn_traces_started ON turn_traces(started_at);
            CREATE TABLE IF NOT EXISTS turn_trace_requests (
                trace_id TEXT NOT NULL,
                call_index INTEGER NOT NULL,
                size_bytes INTEGER NOT NULL,
                request_text TEXT NOT NULL,
                PRIMARY KEY (trace_id, call_index)
            );
        """),

        // 7: per-session permission mode (issue #55); NULL = the settings default (DefaultPermissionMode)
        new("""
            ALTER TABLE chat_sessions ADD COLUMN permission_mode TEXT;
        """),

        // 8: chat session management (issue #60): pinned sessions and the session a fork was branched from
        new("""
            ALTER TABLE chat_sessions ADD COLUMN pinned INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE chat_sessions ADD COLUMN forked_from_session_id TEXT;
        """)
    ];

    public static int LatestVersion => Migrations.Length;

    public SchemaMigrator(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public int Migrate() => MigrateTo(Migrations.Length);

    /// <summary>Applies pending migrations up to and including <paramref name="targetVersion"/>; never downgrades.</summary>
    public int MigrateTo(int targetVersion)
    {
        using var conn = _db.OpenConnection();
        Execute(conn, "PRAGMA journal_mode = WAL;");

        var current = GetVersion(conn);
        for (var version = current + 1; version <= Math.Min(targetVersion, Migrations.Length); version++)
        {
            using var tx = conn.BeginTransaction();
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = Migrations[version - 1].Sql;
                cmd.ExecuteNonQuery();
            }
            Migrations[version - 1].MigrateData?.Invoke(conn, tx);
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = $"PRAGMA user_version = {version};";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }

        return GetVersion(conn);
    }

    public static int GetVersion(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static void Execute(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
