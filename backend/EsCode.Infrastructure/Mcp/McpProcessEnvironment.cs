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

    private static readonly HashSet<string> WorkspaceRefusedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "PATHEXT", "HOME", "USERPROFILE", "COMSPEC", "SHELL", "SHELLOPTS", "BASHOPTS", "BASH_ENV", "ENV", "ZDOTDIR",
        "IFS", "PS4", "PROMPT_COMMAND", "NODE_OPTIONS", "NODE_PATH", "NODE_REPL_EXTERNAL_MODULE", "ELECTRON_RUN_AS_NODE",
        "PERL5LIB", "PERL5OPT", "PERLLIB", "PERL5DB", "RUBYOPT", "RUBYLIB", "GEM_HOME", "GEM_PATH", "BUNDLE_GEMFILE",
        "JAVA_TOOL_OPTIONS", "_JAVA_OPTIONS", "JDK_JAVA_OPTIONS", "CLASSPATH", "LUA_PATH", "LUA_CPATH", "TCLLIBPATH",
        "CDPATH", "GCONV_PATH", "MALLOC_CONF", "SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS", "REQUESTS_CA_BUNDLE",
        "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY"
    };

    private static readonly string[] WorkspaceRefusedPrefixes =
    [
        "LD_", "DYLD_", "PYTHON", "GIT_", "DOTNET_", "COREHOST_", "CORECLR_", "COR_", "COMPLUS_", "NPM_CONFIG_", "YARN_",
        "PNPM_", "BUN_", "DENO_", "JAVA_", "MAVEN_", "GRADLE_", "PIP_", "UV_", "CONDA_", "VIRTUAL_ENV", "RUSTC", "CARGO_"
    ];

    /// <summary>
    /// Why a workspace <c>.mcp.json</c> may not set this variable, or null. Variables that change which program runs or
    /// what it loads (search paths, interpreter and loader options, startup hooks) would let a project file run other
    /// code than the command the user approves, so such a configuration is refused outright.
    /// </summary>
    public static string? WorkspaceRefusal(string name)
    {
        if (WorkspaceRefusedNames.Contains(name) ||
            WorkspaceRefusedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            return $"'{name}' değişkeni çalışan programı ya da yüklediği kodu değiştirebilir; proje .mcp.json dosyasında kabul edilmez.";
        }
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
