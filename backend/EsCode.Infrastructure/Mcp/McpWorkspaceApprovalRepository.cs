using System.Text.Json;
using EsCode.Infrastructure.Persistence;

namespace EsCode.Infrastructure.Mcp;

/// <summary>Approvals of workspace MCP servers (table <c>mcp_workspace_approvals</c>, migration 4), keyed by server key.</summary>
internal sealed class McpWorkspaceApprovalRepository
{
    private const string Table = "mcp_workspace_approvals";
    private readonly SqliteConnectionFactory _db;

    public McpWorkspaceApprovalRepository(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public McpWorkspaceApproval? Get(string key)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT json_value FROM {Table} WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", key);
        return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<McpWorkspaceApproval>(json, SqliteJson.Options) : null;
    }

    public void Save(McpWorkspaceApproval approval)
    {
        using var conn = _db.OpenConnection();
        SqliteJson.UpsertRow(conn, Table, approval.Key, approval, hasTimestamp: true);
    }
}
