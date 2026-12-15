namespace EsCode.Application.Models;

/// <summary>One tool a server offers, as shown in the MCP panel.</summary>
/// <param name="Name">The tool's own name on the server.</param>
/// <param name="ExposedName">The name the model sees (<c>mcp__server__tool</c>); null when the tool was skipped.</param>
/// <param name="Description">The server's description, length-capped; untrusted text, render as plain text.</param>
/// <param name="Approval"><c>ask</c> or <c>always</c>.</param>
/// <param name="ReadOnly">The user marked the tool read-only, so it is also offered in Plan and Ask modes.</param>
/// <param name="SkippedReason">Why the tool is not offered to the model (for example an oversized schema).</param>
public sealed record McpToolInfo(
    string Name,
    string? ExposedName,
    string Description,
    string Approval,
    bool ReadOnly,
    string? SkippedReason = null);
