namespace EsCode.Domain.Entities;

/// <summary>
/// A question a background job is waiting on (terminal command, MCP tool call or web host). It is answered through
/// the usual approval endpoint with <see cref="ApprovalId"/>; at <see cref="ExpiresAtUtc"/> it is rejected.
/// </summary>
public sealed class AgentJobApproval
{
    public string ApprovalId { get; set; } = string.Empty;

    /// <summary><c>terminal</c>, <c>mcp</c> or <c>web</c>.</summary>
    public string Kind { get; set; } = "terminal";

    public string Command { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
}
