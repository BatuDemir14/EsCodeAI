using System.Text.Json;

namespace EsCode.Infrastructure.Mcp;

/// <summary>A ready server's tool under the name the model sees.</summary>
internal sealed record McpToolBinding(McpServerRuntime Runtime, string ToolName, string ExposedName, string Description, JsonElement Schema)
{
    public string ServerKey => Runtime.Definition.Key;
    public string ServerName => Runtime.Definition.Name;
}
