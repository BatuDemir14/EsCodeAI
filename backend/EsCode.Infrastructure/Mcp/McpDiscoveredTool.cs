using System.Text.Json;

namespace EsCode.Infrastructure.Mcp;

/// <summary>A tool from <c>tools/list</c> after validation: schema checked and capped, description cleaned and capped.</summary>
/// <param name="Schema">The input schema to send to the model; null when the tool is skipped.</param>
/// <param name="IsRejectedName">The server's name for the tool was invalid; <paramref name="Name"/> is a cleaned display form and is never called.</param>
internal sealed record McpDiscoveredTool(string Name, string Description, JsonElement? Schema, string? SkippedReason, bool IsRejectedName = false);
