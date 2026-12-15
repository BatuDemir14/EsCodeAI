using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Models;
using EsCode.Application.Services;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Observability;

/// <summary>
/// Marks a tool record whose result may hold secrets, at the source, so exports can leave it out whatever the
/// command looked like: a file argument whose resolved real path (links followed) is a dotenv file, or a result
/// that looks like dotenv content. The disk is only touched for an allowed call of a file-reading tool, and only for
/// a path that lies lexically inside a workspace root; UNC (<c>\\host\share</c>, <c>//host</c>) and device paths
/// (<c>\\?\</c>, <c>\\.\</c>) are never probed (on Windows probing them can contact a remote host). Everything
/// else is judged by its name only. Content checks (one <c>NAME=value</c> line with a secret-ish name, or three or more such lines,
/// also as <c>path:line:</c> grep output). The name-based checks of <see cref="SecretRedactor"/> stay as a second layer.
/// </summary>
public static partial class SecretSourceMarker
{
    /// <summary>Tools whose path argument is a file they read; only these are probed on disk.</summary>
    private static readonly HashSet<string> FileReadingTools = new(StringComparer.OrdinalIgnoreCase) { "read_file", "code_file_outline" };

    private static readonly string[] PathProperties = ["path", "file", "file_path", "filePath", "filename", "paths", "files", "target"];

    /// <param name="resolveRealPath">
    /// Disk probe: the real path of an existing file (links followed), or null. Injected by tests; it is only ever
    /// called with a path inside a workspace root.
    /// </param>
    public static void Mark(
        LlmToolCall call,
        ToolExecutionRecord record,
        IReadOnlyList<string> workspaceRoots,
        Func<string, string?>? resolveRealPath = null)
    {
        if (record.ContainsSecretsHint) return;
        record.ContainsSecretsHint =
            SecretRedactor.ArgumentsTouchEnvFile(call.ArgumentsJson) ||
            (record.Allowed && FileReadingTools.Contains(call.Name) &&
                ReadsEnvFile(call.ArgumentsJson, workspaceRoots, resolveRealPath ?? ResolveRealPath)) ||
            LooksLikeDotEnv(record.ResultContent);
    }

    /// <summary>True for content with a secret-ish <c>NAME=value</c> line, or three or more <c>NAME=value</c> lines.</summary>
    public static bool LooksLikeDotEnv(string? content)
    {
        if (string.IsNullOrEmpty(content) || !content.Contains('=')) return false;
        int lines = 0;
        foreach (var line in content.AsSpan().EnumerateLines())
        {
            if (AssignmentName(line) is { } name && (SecretishName().IsMatch(name) || ++lines >= 3)) return true;
        }
        return false;
    }

    /// <summary>The NAME of a <c>NAME=value</c> line (optionally <c>path:12:</c> or <c>export </c> in front); null otherwise.</summary>
    private static string? AssignmentName(ReadOnlySpan<char> line)
    {
        int eq = line.IndexOf('=');
        if (eq < 2 || eq + 1 >= line.Length || char.IsWhiteSpace(line[eq + 1])) return null;
        var head = line[..eq].TrimStart();
        // grep / ripgrep prefix "path:12:"
        int colon = head.LastIndexOf(':');
        if (colon >= 0)
        {
            var before = head[..colon];
            int numStart = before.LastIndexOf(':');
            if (numStart < 0 || colon - numStart < 2 || !IsDigits(before[(numStart + 1)..])) return null;
            head = head[(colon + 1)..].TrimStart();
        }
        if (head.StartsWith("export ", StringComparison.Ordinal)) head = head[7..].TrimStart();
        if (head.Length is < 2 or > 64 || !char.IsAsciiLetterUpper(head[0])) return null;
        foreach (var c in head)
        {
            if (!char.IsAsciiLetterUpper(c) && !char.IsAsciiDigit(c) && c != '_') return null;
        }
        return head.ToString();
    }

    private static bool IsDigits(ReadOnlySpan<char> s)
    {
        if (s.IsEmpty) return false;
        foreach (var c in s) if (!char.IsAsciiDigit(c)) return false;
        return true;
    }

    private static bool ReadsEnvFile(string argumentsJson, IReadOnlyList<string> roots, Func<string, string?> resolveRealPath)
    {
        foreach (var candidate in FileArguments(argumentsJson))
        {
            if (SecretRedactor.IsEnvFilePath(candidate)) return true;
            if (IsRemoteOrDevicePath(candidate)) continue;
            WorkspaceAddress.TrySplit(candidate, out _, out var relative);
            foreach (var full in InsideRoots(relative, roots))
            {
                if (resolveRealPath(full) is { } real && SecretRedactor.IsEnvFilePath(real)) return true;
            }
        }
        return false;
    }

    /// <summary>UNC, <c>//host</c> and device paths, in either slash style.</summary>
    public static bool IsRemoteOrDevicePath(string path)
    {
        var p = path.Trim();
        return p.Length >= 2 && (p[0] is '\\' or '/') && (p[1] is '\\' or '/');
    }

    /// <summary>The full paths (computed without touching the disk) of <paramref name="relative"/> that lie inside a root.</summary>
    private static IEnumerable<string> InsideRoots(string relative, IReadOnlyList<string> roots)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root) || IsRemoteOrDevicePath(root)) continue;
            string fullRoot, full;
            try
            {
                fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
                full = Path.GetFullPath(Path.IsPathFullyQualified(relative) ? relative : Path.Combine(fullRoot, relative));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }
            if (IsRemoteOrDevicePath(full)) continue;
            if (full.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison)) yield return full;
        }
    }

    private static string? ResolveRealPath(string full)
    {
        try
        {
            if (!File.Exists(full)) return null;
            return new FileInfo(full).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? full;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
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

    [GeneratedRegex(@"KEY|TOKEN|SECRET|PASSW|PWD|CREDENTIAL|AUTH|PRIVATE|CONNECTION|DSN|DATABASE_URL", RegexOptions.CultureInvariant)]
    private static partial Regex SecretishName();
}
