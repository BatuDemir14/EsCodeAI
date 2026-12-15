namespace EsCode.Application.Models;

/// <summary>A name and its value from a workspace <c>.mcp.json</c> (project content, not the user's secret), shortened for display.</summary>
public sealed record McpApprovalValue(string Name, string Value);
