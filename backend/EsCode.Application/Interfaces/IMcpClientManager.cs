using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Runs the configured MCP servers: starts them (<c>initialize</c>, <c>tools/list</c>), calls their tools, restarts
/// a crashed server once and stops them with the app. User-level servers are trusted; servers from a workspace
/// <c>.mcp.json</c> start only after the user approved their exact command.
/// </summary>
public interface IMcpClientManager
{
    /// <summary>Status of every user server and of the servers of the workspace's roots; starts what should run (in the background).</summary>
    Task<IReadOnlyList<McpServerStatus>> GetStatusAsync(Workspace? workspace, CancellationToken ct = default);

    /// <summary>Starts every enabled (and, for workspace servers, approved) server that is not running and stops removed ones.</summary>
    Task SyncAsync(Workspace? workspace, CancellationToken ct = default);

    /// <summary>Runs <see cref="SyncAsync"/> for the workspace in the background unless one is running; never waits.</summary>
    void EnsureStarted(Workspace? workspace);

    /// <summary>Stops and starts the server again (also after a failure). False when the key is unknown.</summary>
    Task<bool> RestartAsync(string serverKey, Workspace? workspace, CancellationToken ct = default);

    /// <summary>Stops the server and kills its process tree.</summary>
    Task StopAsync(string serverKey);

    /// <summary>Stops every workspace server whose root is <paramref name="rootPath"/> or lies below it (a background job's worktree).</summary>
    Task StopWorkspaceServersAsync(string rootPath);

    /// <summary>The last stderr lines of a stdio server (at most 200).</summary>
    IReadOnlyList<string> GetLog(string serverKey);

    /// <summary>Records the user's approval of the workspace server's exact configuration and starts it.</summary>
    Task<bool> ApproveWorkspaceServerAsync(Workspace workspace, string serverKey, string fingerprint, CancellationToken ct = default);

    /// <summary>Changes the approval setting of one tool. False when the server is unknown.</summary>
    Task<bool> SetToolPolicyAsync(string serverKey, string toolName, McpToolPolicy policy, CancellationToken ct = default);

    /// <summary>The tools of every ready server relevant to the workspace, in a stable order, with namespaced names.</summary>
    IReadOnlyList<IToolHandler> GetToolHandlers(Workspace? workspace);
}
