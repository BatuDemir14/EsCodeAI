using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>
/// Migration 4: the working MCP client. Adds <c>mcp_workspace_approvals</c> (approvals of servers from a workspace
/// <c>.mcp.json</c>) and rewrites stored <c>mcp_servers</c> rows from the old shape (<c>commandOrUrl</c> and one
/// <c>arguments</c> string) to the new one (<c>command</c>, an <c>args</c> array, <c>url</c>, <c>env</c>,
/// <c>headers</c>, <c>toolPolicies</c>), keeping id, name, transport and the enabled flag.
/// </summary>
internal static class McpSchemaMigration
{
    public const string Sql = """
        CREATE TABLE IF NOT EXISTS mcp_workspace_approvals (
            id TEXT PRIMARY KEY,
            json_value TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        """;

    public static void MigrateData(SqliteConnection conn, SqliteTransaction tx)
    {
        var rows = new List<(string Id, string Json)>();
        using (var read = conn.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = "SELECT id, json_value FROM mcp_servers;";
            using var reader = read.ExecuteReader();
            while (reader.Read()) rows.Add((reader.GetString(0), reader.GetString(1)));
        }

        foreach (var (id, json) in rows)
        {
            if (JsonNode.Parse(json) is not JsonObject old || old.ContainsKey("args")) continue;

            var transport = string.Equals((old["transport"]?.GetValue<string>() ?? "stdio").Trim(), "http", StringComparison.OrdinalIgnoreCase) ? "http" : "stdio";
            var commandOrUrl = old["commandOrUrl"]?.GetValue<string>() ?? string.Empty;
            var arguments = old["arguments"]?.GetValue<string>() ?? string.Empty;
            var tokens = transport == "stdio" ? SplitCommandLine(commandOrUrl + " " + arguments) : [];

            var migrated = new JsonObject
            {
                ["id"] = id,
                ["name"] = old["name"]?.GetValue<string>() ?? id,
                ["transport"] = transport,
                ["command"] = tokens.Count > 0 ? tokens[0] : string.Empty,
                ["args"] = new JsonArray(tokens.Skip(1).Select(t => (JsonNode?)JsonValue.Create(t)).ToArray()),
                ["env"] = new JsonObject(),
                ["url"] = transport == "http" ? commandOrUrl.Trim() : string.Empty,
                ["headers"] = new JsonObject(),
                ["isEnabled"] = old["isEnabled"]?.GetValue<bool>() ?? true,
                ["toolPolicies"] = new JsonObject()
            };

            using var write = conn.CreateCommand();
            write.Transaction = tx;
            write.CommandText = "UPDATE mcp_servers SET json_value = $json WHERE id = $id;";
            write.Parameters.AddWithValue("$json", migrated.ToJsonString());
            write.Parameters.AddWithValue("$id", id);
            write.ExecuteNonQuery();
        }
    }

    /// <summary>Splits on whitespace outside double or single quotes; quotes are removed.</summary>
    public static List<string> SplitCommandLine(string line)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        char? quote = null;
        var inToken = false;
        foreach (var c in line)
        {
            if (quote is not null)
            {
                if (c == quote) quote = null;
                else current.Append(c);
                continue;
            }
            if (c is '"' or '\'')
            {
                quote = c;
                inToken = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (inToken) tokens.Add(current.ToString());
                current.Clear();
                inToken = false;
            }
            else
            {
                current.Append(c);
                inToken = true;
            }
        }
        if (inToken) tokens.Add(current.ToString());
        return tokens;
    }
}
