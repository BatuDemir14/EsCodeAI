using System.Globalization;
using System.Text.Json;

namespace EsCode.Infrastructure.Tools.Customization;

/// <summary>
/// Lenient argument reading for the customisation tools: keys match case-insensitively and small models' habits
/// (numbers and booleans sent as strings) are accepted.
/// </summary>
public sealed class CustomizationToolArgs
{
    private readonly Dictionary<string, JsonElement> _values = new(StringComparer.OrdinalIgnoreCase);

    private CustomizationToolArgs()
    {
    }

    public static CustomizationToolArgs Parse(string? json)
    {
        var args = new CustomizationToolArgs();
        if (string.IsNullOrWhiteSpace(json)) return args;
        try
        {
            var root = JsonElement.Parse(json);
            if (root.ValueKind != JsonValueKind.Object) return args;
            foreach (var property in root.EnumerateObject()) args._values.TryAdd(property.Name, property.Value);
        }
        catch (JsonException)
        {
            // Unparseable arguments read as empty: every tool then reports its missing parameters.
        }
        return args;
    }

    public string? Text(params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!_values.TryGetValue(key, out var value)) continue;
            if (value.ValueKind == JsonValueKind.String) return value.GetString();
            if (value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False) return value.GetRawText();
        }
        return null;
    }

    public bool Flag(string key) =>
        _values.TryGetValue(key, out var value) &&
        (value.ValueKind == JsonValueKind.True ||
         (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var parsed) && parsed));

    /// <summary>The number, null when absent; <paramref name="invalid"/> is set for a value that is not a whole number.</summary>
    public int? Number(string key, out bool invalid)
    {
        invalid = false;
        if (!_values.TryGetValue(key, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        if (value.ValueKind == JsonValueKind.String &&
            int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }
        invalid = true;
        return null;
    }
}
