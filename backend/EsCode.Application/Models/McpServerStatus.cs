namespace EsCode.Application.Models;

/// <summary>State of one MCP server for the MCP panel.</summary>
/// <param name="Key">Stable id: the stored id of a user server, or <c>ws-…</c> for a workspace server.</param>
/// <param name="Source"><c>user</c> (configured in the app) or <c>workspace</c> (from a <c>.mcp.json</c>).</param>
/// <param name="Approval">Set for workspace servers that wait for the user's approval.</param>
public sealed record McpServerStatus(
    string Key,
    string Name,
    string Source,
    string Transport,
    bool IsEnabled,
    McpServerState State,
    string? Error,
    IReadOnlyList<McpToolInfo> Tools,
    int RestartCount,
    string? WorkspaceRoot = null,
    McpApprovalRequest? Approval = null);
