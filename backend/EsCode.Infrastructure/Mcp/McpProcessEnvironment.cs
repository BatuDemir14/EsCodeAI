namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// The environment of a stdio MCP server. It starts empty: only a minimal base needed to run programs at all
/// (PATH, HOME, temp folders, locale, the Windows system variables) is copied from the app, then the variables the
/// server configuration lists. Nothing else reaches the server: no <c>ESCODE_*</c> tokens, no provider API keys,
/// no proxy credentials.
/// </summary>
internal static class McpProcessEnvironment
{
    private static readonly string[] BaseVariables =
    [
        "PATH", "PATHEXT", "HOME", "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "USER", "USERNAME", "LOGNAME",
        "TEMP", "TMP", "TMPDIR", "LANG", "LC_ALL", "LC_CTYPE",
        "SYSTEMROOT", "SYSTEMDRIVE", "WINDIR", "COMSPEC", "APPDATA", "LOCALAPPDATA", "PROGRAMDATA",
        "PROGRAMFILES", "PROGRAMFILES(X86)", "COMMONPROGRAMFILES", "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "OS",
        "DOTNET_ROOT"
    ];

    /// <summary>Why a configured variable name is refused, or null when it is accepted.</summary>
    public static string? ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Ortam değişkeni adı boş olamaz.";
        if (name.Contains('=') || name.Contains('\0') || name.Any(char.IsWhiteSpace))
            return $"Geçersiz ortam değişkeni adı: '{name}'.";
        if (name.StartsWith("ESCODE_", StringComparison.OrdinalIgnoreCase))
            return $"'{name}': ESCODE_ ile başlayan değişkenler MCP sunucularına verilemez.";
        return null;
    }

    public static Dictionary<string, string> Build(IReadOnlyDictionary<string, string> configured)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var result = new Dictionary<string, string>(comparer);
        foreach (var name in BaseVariables)
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(value)) result[name] = value;
        }

        foreach (var (name, value) in configured)
        {
            if (ValidateName(name) is null) result[name] = value ?? string.Empty;
        }
        return result;
    }
}
