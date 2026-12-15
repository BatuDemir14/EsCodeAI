using System.Text.Json;
using System.Text.Json.Nodes;

namespace EsCode.Infrastructure.Llm;

/// <summary>
/// Google Gemini's OpenAI-compatible endpoint (<c>generativelanguage.googleapis.com/v1beta/openai</c>).
/// The base URL is used as given (Google documents <c>.../v1beta/openai/chat/completions</c>; no <c>/v1</c>
/// segment is appended). Model ids are sent without the <c>models/</c> resource prefix that the model list returns, and object
/// schemas with an empty <c>properties</c> map are sent as a bare <c>{"type":"object"}</c>, the form Google's
/// function-calling documentation uses for parameterless functions.
/// </summary>
public sealed class GeminiOpenAiDialect : IOpenAiDialect
{
    private const string ModelResourcePrefix = "models/";

    public string Name => "gemini";

    public bool SupportsStreamOptions => true;

    /// <summary>Gemini's OpenAI-compatible endpoint documents <c>response_format</c> with <c>json_object</c>.</summary>
    public bool SupportsJsonResponseFormat => true;

    public string ResolveApiRoot(string? baseUrl) => (baseUrl ?? string.Empty).Trim().TrimEnd('/');

    public string NormalizeModelId(string modelId)
    {
        var trimmed = (modelId ?? string.Empty).Trim();
        return trimmed.StartsWith(ModelResourcePrefix, StringComparison.OrdinalIgnoreCase)
            ? trimmed[ModelResourcePrefix.Length..]
            : trimmed;
    }

    public object SanitizeToolSchema(object schema)
    {
        var node = JsonSerializer.SerializeToNode(schema);
        if (node is null) return schema;
        RemoveEmptyProperties(node);
        return node;
    }

    private static void RemoveEmptyProperties(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            if (obj["properties"] is JsonObject { Count: 0 })
            {
                obj.Remove("properties");
            }

            foreach (var child in obj.Select(p => p.Value).ToList())
            {
                if (child is not null) RemoveEmptyProperties(child);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is not null) RemoveEmptyProperties(item);
            }
        }
    }
}
