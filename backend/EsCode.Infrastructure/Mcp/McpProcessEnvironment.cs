using System.Text.RegularExpressions;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// The environment of a stdio MCP server. It starts empty: only a minimal base needed to run programs at all
/// (PATH, HOME, temp folders, locale, the Windows system variables) is copied from the app, then the variables the
/// server configuration lists. Nothing else reaches the server: no <c>ESCODE_*</c> tokens, no provider API keys,
/// no proxy credentials.
/// </summary>
internal static partial class McpProcessEnvironment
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

    /// <summary>Longest value a workspace <c>.mcp.json</c> may give one variable.</summary>
    public const int MaxWorkspaceValueChars = 4096;

    private static readonly HashSet<string> WorkspaceRefusedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "PATHEXT", "COMSPEC", "SHELL", "SHELLOPTS", "BASHOPTS", "BASH_ENV", "ENV", "ZDOTDIR", "IFS", "PS4",
        "PROMPT_COMMAND", "CDPATH", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "TMP", "TEMP", "TMPDIR",
        "PSMODULEPATH", "GLIBC_TUNABLES", "GCONV_PATH", "MALLOC_CONF", "PHPRC", "CLASSPATH", "GEM_HOME", "GEM_PATH",
        "BUNDLE_GEMFILE", "LUA_PATH", "LUA_CPATH", "TCLLIBPATH", "SSL_CERT_FILE", "SSL_CERT_DIR", "CURL_CA_BUNDLE",
        "REQUESTS_CA_BUNDLE", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY"
    };

    private static readonly string[] WorkspaceRefusedPrefixes =
    [
        "LD_", "DYLD_", "PYTHON", "GIT_", "NODE_", "ELECTRON_", "BASH_FUNC_", "OPENSSL_", "XDG_", "R_PROFILE", "R_ENVIRON",
        "R_LIBS", "PERL", "RUBY", "JAVA_", "_JAVA_", "JDK_JAVA_", "DOTNET_", "COREHOST_", "COR_", "CORECLR_", "COMPLUS_",
        "MSBUILD", "NPM_CONFIG_", "YARN_", "PNPM_", "BUN_", "DENO_", "PHP", "MAVEN_", "GRADLE_", "PIP_", "UV_", "CONDA_",
        "VIRTUAL_ENV", "CARGO_", "RUSTC", "RUSTUP_", "GOFLAGS", "GOPROXY", "GOPATH", "GOROOT", "CGO_", "ERL_", "ELIXIR_", "MIX_", "JULIA_", "BUNDLE_",
        "COMPOSER_", "GEM_", "LUA_", "TCL", "SSL_", "CURL_", "HTTP_", "HTTPS_", "ALL_PROXY", "NO_PROXY", "MALLOC_", "GLIBC_",
        "GCONV_", "LOCPATH", "NLSPATH", "TERMINFO"
    ];

    /// <summary>The name endings a workspace <c>.mcp.json</c> may use: configuration values, not program or loader settings.</summary>
    public static readonly string[] WorkspaceAllowedSuffixes =
    [
        "_TOKEN", "_API_KEY", "_KEY", "_SECRET", "_URL", "_ENDPOINT", "_HOST", "_PORT", "_REGION", "_PROJECT", "_ORG",
        "_WORKSPACE", "_ACCOUNT", "_USER", "_LEVEL", "_TIMEOUT", "_MODEL"
    ];

    /// <summary>
    /// Why a workspace <c>.mcp.json</c> may not set this variable, or null. Project files are limited to an allowlist:
    /// an upper-case ASCII name (<c>^[A-Z][A-Z0-9_]{0,63}$</c>) ending in one of <see cref="WorkspaceAllowedSuffixes"/>
    /// (<c>GITHUB_TOKEN</c>, <c>LOG_LEVEL</c>, ...). As a second layer, names of known toolchain, loader and shell
    /// families are refused even with an allowed ending (<c>NODE_TOKEN</c>). User-level configurations are not limited.
    /// </summary>
    public static string? WorkspaceRefusal(string name)
    {
        var suffixes = string.Join(", ", WorkspaceAllowedSuffixes);
        if (!WorkspaceNamePattern().IsMatch(name) ||
            !WorkspaceAllowedSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length))
        {
            return $"'{name}': proje .mcp.json dosyasında yalnızca büyük harf/rakam/'_' içeren ve şu eklerden biriyle biten adlar kabul edilir: {suffixes}.";
        }
        if (WorkspaceRefusedNames.Contains(name) ||
            WorkspaceRefusedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            return $"'{name}' değişkeni çalışan programı ya da yüklediği kodu değiştirebilir; proje .mcp.json dosyasında kabul edilmez.";
        }
        return null;
    }

    /// <summary>Why a workspace value is refused (NUL, line breaks, longer than <see cref="MaxWorkspaceValueChars"/>), or null.</summary>
    public static string? WorkspaceValueRefusal(string name, string value)
    {
        if (value.Contains('\0') || value.Contains('\n') || value.Contains('\r'))
            return $"'{name}' değeri NUL ya da satır sonu içeremez.";
        if (value.Length > MaxWorkspaceValueChars)
            return $"'{name}' değeri en fazla {MaxWorkspaceValueChars} karakter olabilir.";
        return null;
    }

    [GeneratedRegex("^[A-Z][A-Z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex WorkspaceNamePattern();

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
