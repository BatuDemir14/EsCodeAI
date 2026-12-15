using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Hooks;

/// <summary>
/// Which environment variables a hook definition may set. A workspace (project) hook gets a true allowlist: the
/// name must look like <c>^[A-Z][A-Z0-9_]{0,63}$</c>, end with one of <see cref="AllowedWorkspaceSuffixes"/> and not
/// start with a loader or toolchain family (<see cref="RefusedWorkspacePrefixes"/>), so a project can never steer
/// how a program loads code. A user hook may set any well-formed name. Neither may set <c>ESCODE_*</c>, and values
/// are single-line and at most <see cref="MaxValueChars"/> characters.
/// </summary>
public static class HookEnvNames
{
    public const int MaxValueChars = 4096;
    public const int MaxVariables = 20;

    public static readonly IReadOnlyList<string> AllowedWorkspaceSuffixes =
    [
        "_TOKEN", "_API_KEY", "_KEY", "_SECRET", "_URL", "_ENDPOINT", "_HOST", "_PORT", "_REGION", "_PROJECT",
        "_ORG", "_WORKSPACE", "_ACCOUNT", "_USER", "_LEVEL", "_TIMEOUT", "_MODEL"
    ];

    public static readonly IReadOnlyList<string> RefusedWorkspacePrefixes =
    [
        "LD_", "DYLD_", "NODE_", "PYTHON", "GIT_", "BASH_FUNC_", "DOTNET_", "COR_", "CORECLR_", "JAVA_", "_JAVA_",
        "OPENSSL_", "XDG_", "PERL", "RUBY", "PHP", "GOFLAGS", "GOPROXY", "GOPATH", "GOROOT", "CGO_", "ERL_", "ELIXIR_", "JULIA_", "R_LIBS", "R_PROFILE",
        "R_ENVIRON", "BUNDLE_", "COMPOSER_", "CARGO_", "RUSTC", "NPM_CONFIG_", "YARN_", "MSBUILD", "ELECTRON_"
    ];

    private static readonly Regex WorkspaceName = new("^[A-Z][A-Z0-9_]{0,63}$", RegexOptions.CultureInvariant);
    private static readonly Regex UserName = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant);

    /// <summary>Null when the variable may be set; otherwise the Turkish reason.</summary>
    public static string? Validate(string name, string? value, bool isWorkspaceHook)
    {
        if (name.StartsWith("ESCODE_", StringComparison.OrdinalIgnoreCase))
        {
            return $"'{name}': ESCODE_ ile başlayan değişkenler uygulamaya ayrılmıştır.";
        }

        if (isWorkspaceHook)
        {
            if (!WorkspaceName.IsMatch(name))
            {
                return $"'{name}': proje hook'larında değişken adı büyük harf, rakam ve '_' olmalı (en fazla 64 karakter).";
            }
            if (RefusedWorkspacePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            {
                return $"'{name}': yükleyici/araç zinciri değişkenleri proje hook'larında ayarlanamaz.";
            }
            if (!AllowedWorkspaceSuffixes.Any(s => name.EndsWith(s, StringComparison.Ordinal)))
            {
                return $"'{name}': proje hook'ları yalnızca şu sonlarla biten değişkenleri ayarlayabilir: {string.Join(", ", AllowedWorkspaceSuffixes)}.";
            }
        }
        else if (!UserName.IsMatch(name))
        {
            return $"'{name}': geçersiz değişken adı.";
        }

        if (value is null) return $"'{name}': değer metin olmalı.";
        if (value.Length > MaxValueChars) return $"'{name}': değer {MaxValueChars} karakteri aşıyor.";
        if (value.IndexOfAny(['\0', '\n', '\r']) >= 0) return $"'{name}': değer satır sonu veya NUL içeremez.";
        return null;
    }
}
