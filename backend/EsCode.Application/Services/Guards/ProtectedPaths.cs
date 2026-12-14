namespace EsCode.Application.Services.Guards;

/// <summary>
/// Files whose every change is asked about (issue #52), whatever the change: CI workflows
/// (<c>.github/workflows/**</c>), lock files and environment files (<c>.env*</c>). Matching is by file name and
/// path segments, case-insensitive (so <c>.GitHub/Workflows</c> on a case-insensitive file system is covered too).
/// </summary>
public static class ProtectedPaths
{
    public const string WorkflowRule = "ci-workflow";
    public const string LockFileRule = "lock-file";
    public const string EnvFileRule = "env-file";

    private static readonly HashSet<string> LockFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "package-lock.json", "npm-shrinkwrap.json", "yarn.lock", "pnpm-lock.yaml", "bun.lockb", "bun.lock",
        "Cargo.lock", "poetry.lock", "Pipfile.lock", "composer.lock", "Gemfile.lock", "go.sum", "go.work.sum",
        "packages.lock.json", "uv.lock", "pdm.lock", "flake.lock", "mix.lock", "pubspec.lock", "Podfile.lock",
        "gradle.lockfile", "Package.resolved", "deno.lock", "conda-lock.yml"
    };

    /// <summary>The rule a path falls under, or null. <paramref name="relativePath"/> uses either slash.</summary>
    public static string? RuleFor(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').Trim('/');
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return null;
        var name = segments[^1];

        for (int i = 0; i + 2 < segments.Length; i++)
        {
            if (segments[i].Equals(".github", StringComparison.OrdinalIgnoreCase) &&
                segments[i + 1].Equals("workflows", StringComparison.OrdinalIgnoreCase))
            {
                return WorkflowRule;
            }
        }

        if (LockFileNames.Contains(name) || name.EndsWith(".lockfile", StringComparison.OrdinalIgnoreCase)) return LockFileRule;
        if (name.StartsWith(".env", StringComparison.OrdinalIgnoreCase)) return EnvFileRule;
        return null;
    }

    public static string TextFor(string rule) => rule switch
    {
        WorkflowRule => "CI iş akışı dosyası (.github/workflows) değişiyor",
        LockFileRule => "Kilit dosyası (lock file) değişiyor",
        EnvFileRule => "Ortam değişkeni dosyası (.env) değişiyor",
        _ => rule
    };
}
