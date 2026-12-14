using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Models;
using EsCode.Application.Services;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Observability;

/// <summary>
/// Marks a tool record whose result may hold secrets, at the source, so exports can leave it out whatever the
/// command looked like: a file argument whose resolved real path (links followed) is a dotenv file, or a result
/// that looks like dotenv content (one <c>NAME=value</c> line with a secret-ish name, or three or more such lines,
/// also as <c>path:line:</c> grep output). The name-based checks of <see cref="SecretRedactor"/> stay as a second layer.
/// </summary>
public static partial class SecretSourceMarker
{
    private static readonly string[] PathProperties = ["path", "file", "file_path", "filePath", "filename", "paths", "files", "target"];

    public static void Mark(LlmToolCall call, ToolExecutionRecord record, IReadOnlyList<string> workspaceRoots)
    {
        if (record.ContainsSecretsHint) return;
        record.ContainsSecretsHint =
            SecretRedactor.ArgumentsTouchEnvFile(call.ArgumentsJson) ||
            ReadsEnvFile(call.ArgumentsJson, workspaceRoots) ||
            LooksLikeDotEnv(record.ResultContent);
    }

    /// <summary>True for content with a secret-ish <c>NAME=value</c> line, or three or more <c>NAME=value</c> lines.</summary>
    public static bool LooksLikeDotEnv(string? content)
    {
        if (string.IsNullOrEmpty(content)) return false;
        int lines = 0;
        foreach (Match m in DotEnvAssignment().Matches(content))
        {
            if (SecretishName().IsMatch(m.Groups["name"].Value) || ++lines >= 3) return true;
        }
        return false;
    }

    private static bool ReadsEnvFile(string argumentsJson, IReadOnlyList<string> roots)
    {
        foreach (var candidate in FileArguments(argumentsJson))
        {
            WorkspaceAddress.TrySplit(candidate, out _, out var relative);
            var paths = Path.IsPathFullyQualified(relative)
                ? [relative]
                : roots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => Path.Combine(r, relative));
            foreach (var path in paths)
            {
                if (ResolvedPathIsEnvFile(path)) return true;
            }
        }
        return false;
    }

    private static bool ResolvedPathIsEnvFile(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            if (!File.Exists(full)) return false;
            var real = new FileInfo(full).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? full;
            return SecretRedactor.IsEnvFilePath(real);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static List<string> FileArguments(string argumentsJson)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(argumentsJson)) return found;
        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            Collect(doc.RootElement, null, found);
        }
        catch (JsonException)
        {
            // Not JSON: the name-based check already failed closed on it.
        }
        return found;
    }

    private static void Collect(JsonElement element, string? property, List<string> found)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String when property is not null && PathProperties.Contains(property, StringComparer.OrdinalIgnoreCase):
                if (element.GetString() is { Length: > 0 } value) found.Add(value);
                break;
            case JsonValueKind.Object:
                foreach (var p in element.EnumerateObject()) Collect(p.Value, p.Name, found);
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) Collect(item, property, found);
                break;
        }
    }

    [GeneratedRegex(@"^[ \t]*(?:[^\s:]+:\d+:)?[ \t]*(?:export[ \t]+)?(?<name>[A-Z][A-Z0-9_]{1,63})=\S", RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex DotEnvAssignment();

    [GeneratedRegex(@"KEY|TOKEN|SECRET|PASSW|PWD|CREDENTIAL|AUTH|PRIVATE|CONNECTION|DSN|DATABASE_URL", RegexOptions.CultureInvariant)]
    private static partial Regex SecretishName();
}
