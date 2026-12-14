using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Mcp;

/// <summary>The user's approval of one workspace server's exact configuration (<see cref="Fingerprint"/>), and its tool settings.</summary>
internal sealed class McpWorkspaceApproval
{
    public string Key { get; set; } = string.Empty;
    public string WorkspaceRoot { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>Empty while the server has tool settings but no (current) approval.</summary>
    public string Fingerprint { get; set; } = string.Empty;

    public DateTime? ApprovedAtUtc { get; set; }
    public Dictionary<string, McpToolPolicy> ToolPolicies { get; set; } = [];
}
