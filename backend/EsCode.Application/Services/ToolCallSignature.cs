using System.Buffers;
using System.Text;
using System.Text.Json;

namespace EsCode.Application.Services;

/// <summary>
/// Normalises tool-call arguments so that two calls that mean the same compare equal: insignificant
/// whitespace and the order of object keys do not matter. Text that is not valid JSON is compared with its
/// whitespace outside string literals removed.
/// </summary>
public static class ToolCallSignature
{
    public static string NormalizeArguments(string? argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson)) return "{}";

        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            var buffer = new ArrayBufferWriter<byte>(argumentsJson.Length);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                WriteCanonical(doc.RootElement, writer);
            }
            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }
        catch (JsonException)
        {
            return StripWhitespaceOutsideStrings(argumentsJson);
        }
    }

    private static void WriteCanonical(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(property.Value, writer);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(item, writer);
                }
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static string StripWhitespaceOutsideStrings(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        bool inString = false;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '"' && (i == 0 || raw[i - 1] != '\\'))
            {
                inString = !inString;
                sb.Append(c);
            }
            else if (inString || !char.IsWhiteSpace(c))
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }
}
