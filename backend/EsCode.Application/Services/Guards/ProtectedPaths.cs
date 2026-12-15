namespace EsCode.Application.Services.Guards;

/// <summary>
/// Files whose every change is asked about (issue #52), whatever the change: CI workflows
/// (<c>.github/workflows/**</c>), lock files and environment files (<c>.env*</c>). Matching is by file name and
/// path segments in their <see cref="GuardPath"/> form (case, trailing dots/spaces, look-alike letters folded), plus
/// shared MSBuild configuration (<c>Directory.Build.*</c>, <c>Directory.Packages.props</c>, any <c>.props</c>/<c>.targets</c>)
/// and the project's hook file (<c>.escode/hooks.json</c>), whose entries run commands.
/// </summary>
public static class ProtectedPaths
{
    public const string WorkflowRule = "ci-workflow";
    public const string LockFileRule = "lock-file";
    public const string EnvFileRule = "env-file";
    public const string BuildConfigRule = "build-config";
    public const string PathUnsureRule = "path-unsure";
    public const string EntryConfigRule = "build-entry-config";
    public const string GitInternalsRule = "git-internals";
    public const string HookConfigRule = "hook-config";

    /// <summary>Files that decide what the build/test entry points (npm test, dotnet test, pytest …) execute.</summary>
    private static readonly HashSet<string> EntryConfigNames = new(StringComparer.Ordinal)
    {
        "makefile", "gnumakefile", "justfile", ".justfile", ".npmrc", ".yarnrc", ".yarnrc.yml", "pytest.ini", "conftest.py",
        "setup.cfg", "tox.ini", "noxfile.py", ".mocharc.js", ".mocharc.cjs", ".mocharc.json", ".mocharc.yml", "babel.config.js",
        "build.rs"
    };

    private static readonly string[] EntryConfigPrefixes =
        ["taskfile", "jest.config.", "vitest.config.", "vite.config.", "build.gradle", "settings.gradle", "karma.conf.", "playwright.config.", "webpack.config."];

    private static readonly HashSet<string> LockFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "package-lock.json", "npm-shrinkwrap.json", "yarn.lock", "pnpm-lock.yaml", "bun.lockb", "bun.lock",
        "Cargo.lock", "poetry.lock", "Pipfile.lock", "composer.lock", "Gemfile.lock", "go.sum", "go.work.sum",
        "packages.lock.json", "uv.lock", "pdm.lock", "flake.lock", "mix.lock", "pubspec.lock", "Podfile.lock",
        "gradle.lockfile", "Package.resolved", "deno.lock", "conda-lock.yml"
    };

    /// <summary>
    /// The rule a path falls under, or null. <paramref name="relativePath"/> uses either slash; it is matched in its
    /// <see cref="GuardPath"/> form, and a path that cannot be normalised safely is <see cref="PathUnsureRule"/>.
    /// </summary>
    public static string? RuleFor(string relativePath)
    {
        var path = GuardPath.Normalize(relativePath);
        if (path.Unsure) return PathUnsureRule;
        var segments = path.Path.Split('/');
        var name = segments[^1];

        for (int i = 0; i + 2 < segments.Length; i++)
        {
            if (segments[i] == ".github" && segments[i + 1] == "workflows") return WorkflowRule;
        }

        if (segments.Contains(".git") || name is ".gitmodules" or ".gitattributes") return GitInternalsRule;
        // The project's hook file makes the IDE run commands: every change is the user's decision, in every mode.
        if (name == "hooks.json" && segments.Length >= 2 && segments[^2] == ".escode") return HookConfigRule;
        if (EntryConfigNames.Contains(name) || EntryConfigPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)) || segments.Contains(".cargo") || segments.Contains(".husky"))
        {
            return EntryConfigRule;
        }
        if (LockFileNames.Contains(name) || name.EndsWith(".lockfile", StringComparison.Ordinal)) return LockFileRule;
        if (name.StartsWith(".env", StringComparison.Ordinal)) return EnvFileRule;
        if (name.StartsWith("directory.build.", StringComparison.Ordinal) || name.StartsWith("directory.solution.", StringComparison.Ordinal) || name == "directory.packages.props" ||
            name.EndsWith(".props", StringComparison.Ordinal) || name.EndsWith(".targets", StringComparison.Ordinal))
        {
            return BuildConfigRule;
        }
        return null;
    }

    public static string TextFor(string rule) => rule switch
    {
        WorkflowRule => "CI iş akışı dosyası (.github/workflows) değişiyor",
        LockFileRule => "Kilit dosyası (lock file) değişiyor",
        EnvFileRule => "Ortam değişkeni dosyası (.env) değişiyor",
        BuildConfigRule => "Ortak MSBuild yapılandırması (Directory.Build.*, Directory.Packages.props, .props/.targets) değişiyor",
        PathUnsureRule => "Dosya yolu güvenle çözümlenemedi (kısa ad, kök dışı ya da okunamayan yol); korumalı sayıldı",
        EntryConfigRule => "Derleme/test komutlarının ne çalıştıracağını belirleyen yapılandırma dosyası değişiyor",
        GitInternalsRule => "Git deposunun iç dosyaları (.git) değişiyor",
        HookConfigRule => "Hook yapılandırması (.escode/hooks.json) değişiyor: hook'lar komut çalıştırır",
        _ => rule
    };
}
