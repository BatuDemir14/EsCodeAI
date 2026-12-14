namespace EsCode.Application.Models;

/// <summary>Lifecycle of one MCP server connection.</summary>
public enum McpServerState
{
    Stopped = 0,
    Starting = 1,
    Ready = 2,
    Failed = 3,

    /// <summary>A server from a workspace <c>.mcp.json</c> that the user has not approved (or whose command changed).</summary>
    AwaitingApproval = 4
}
