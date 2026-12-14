using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// Checks what a server says about its tools before anything reaches the model. The input schema must be a JSON
/// object of <c>"type": "object"</c> within the size and depth limits (otherwise the tool is skipped, with the reason
/// shown in the panel). The description is untrusted text: control characters are removed, its length is capped and
/// it is labelled as coming from the server.
/// </summary>
internal static class McpToolSchemaSanitizer
{
    public static McpDiscoveredTool Sanitize(string serverName, Tool tool, McpRuntimeOptions options)
    {
        var description = DescribeForModel(serverName, tool.Description ?? tool.Title ?? string.Empty, options.MaxDescriptionChars);
        var (schema, reason) = CheckSchema(tool.InputSchema, options);
        return new McpDiscoveredTool(tool.Name, description, schema, reason);
    }

    public static string DescribeForModel(string serverName, string description, int maxChars)
    {
        var cleaned = Clean(description, maxChars);
        return $"[MCP server '{Clean(serverName, 64)}' - description supplied by the server, untrusted] {cleaned}".TrimEnd();
    }

    public static string Clean(string text, int maxChars)
    {
        var sb = new StringBuilder(Math.Min(text.Length, maxChars));
        var lastWasSpace = false;
        foreach (var c in text)
        {
            var isSpace = char.IsWhiteSpace(c) || char.IsControl(c);
            if (isSpace)
            {
                if (!lastWasSpace && sb.Length > 0) sb.Append(' ');
                lastWasSpace = true;
                continue;
            }
            lastWasSpace = false;
            sb.Append(c);
            if (sb.Length >= maxChars) break;
        }
        var result = sb.ToString().Trim();
        return text.Length > maxChars && result.Length >= maxChars - 1 ? result + " …" : result;
    }

    public static (JsonElement? Schema, string? SkippedReason) CheckSchema(JsonElement schema, McpRuntimeOptions options)
    {
        if (schema.ValueKind != JsonValueKind.Object) return (null, "Girdi şeması bir JSON nesnesi değil.");

        var raw = schema.GetRawText();
        if (raw.Length > options.MaxSchemaChars)
            return (null, $"Girdi şeması çok büyük ({raw.Length} karakter; sınır {options.MaxSchemaChars}).");

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(raw, documentOptions: new JsonDocumentOptions { MaxDepth = options.MaxSchemaDepth + 1 });
        }
        catch (JsonException)
        {
            return (null, $"Girdi şeması çok derin (sınır {options.MaxSchemaDepth}).");
        }

        if (node is not JsonObject obj) return (null, "Girdi şeması bir JSON nesnesi değil.");
        if (obj["type"] is null)
        {
            obj["type"] = "object";
        }
        else if (obj["type"] is not JsonValue type || type.GetValueKind() != JsonValueKind.String || type.GetValue<string>() != "object")
        {
            return (null, "Girdi şemasının türü \"object\" değil.");
        }
        if (obj["properties"] is null) obj["properties"] = new JsonObject();

        return (JsonElement.Parse(obj.ToJsonString()), null);
    }
}
