using System.Text.Json;

namespace EsCode.Infrastructure.Llm;

/// <summary>
/// Reads the model ids of <c>GET /api/service/models</c>. Accepted shapes: an array, or an object holding the
/// array under <c>models</c>, <c>data</c>, <c>items</c> or <c>result</c>; each item a string or an object with
/// <c>modelKey</c>, <c>key</c>, <c>id</c> or <c>name</c>. Duplicates and embedding models are dropped.
/// </summary>
internal static class LcwGptModelList
{
    private static readonly string[] ArrayProperties = ["models", "data", "items", "result"];
    private static readonly string[] IdProperties = ["modelKey", "key", "id", "name"];

    /// <exception cref="JsonException">The body is not JSON.</exception>
    public static List<string> Parse(string body)
    {
        var root = JsonElement.Parse(body);
        var ids = new List<string>();
        if (FindArray(root) is not { } array) return ids;

        foreach (var item in array.EnumerateArray())
        {
            var id = ReadId(item)?.Trim();
            if (string.IsNullOrEmpty(id) ||
                id.Contains("embed", StringComparison.OrdinalIgnoreCase) ||
                ids.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }
            ids.Add(id);
        }
        return ids;
    }

    private static JsonElement? FindArray(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array) return root;
        if (root.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in ArrayProperties)
        {
            if (root.TryGetProperty(name, out var value))
            {
                if (value.ValueKind == JsonValueKind.Array) return value;
                if (value.ValueKind == JsonValueKind.Object && FindArray(value) is { } nested) return nested;
            }
        }
        return null;
    }

    private static string? ReadId(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.String) return item.GetString();
        if (item.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in IdProperties)
        {
            if (item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
        }
        return null;
    }
}
