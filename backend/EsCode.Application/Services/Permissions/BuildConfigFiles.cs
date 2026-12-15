using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Permissions;

/// <summary>
/// Files a build or test entry point executes as configuration or setup (issue #55): package.json scripts, test runner
/// configuration and setup files (jest/vitest/pytest/conftest.py, *.runsettings, setupTests …), build scripts and
/// project files (*.csproj, Directory.Build.*, *.targets, Makefile, build.gradle, Cargo.toml/build.rs …). When the agent
/// created or changed one of them in the current turn, Auto mode asks before the next build/test entry point, even when
/// the change itself was approved: the entry point would run whatever the new configuration says.
/// </summary>
public static partial class BuildConfigFiles
{
    [GeneratedRegex(
        @"^\s*(npm|yarn|pnpm|bun)\s+(run\s+)?(test|build|lint|typecheck)\b|^\s*npx\s+(tsc|vitest|jest|mocha|eslint)\b|^\s*(vitest|jest|mocha|tsc)\b|" +
        @"^\s*dotnet\s+(build|test)\b|^\s*(pytest|python3?\s+-m\s+(pytest|unittest|py_compile))\b|^\s*node\s+--(test|check)\b|" +
        @"^\s*cargo\s+(test|build|check)\b|^\s*go\s+(test|build|vet)\b|^\s*deno\s+test\b|^\s*(make|gradle|\./gradlew|mvn)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BuildOrTestCommand();

    [GeneratedRegex(
        @"^(package\.json|tsconfig(\..+)?\.json|jsconfig\.json|(jest|vitest|vite|babel|playwright|karma|webpack|rollup|esbuild|eslint)\.config\.[a-z]+|" +
        @"karma\.conf\.[a-z]+|\.babelrc(\.[a-z]+)?|\.mocharc(\.[a-z]+)?|\.eslintrc(\.[a-z]+)?|\.npmrc|\.yarnrc(\.yml)?|" +
        @"(setuptests|test-setup|testsetup|jest\.setup|vitest\.setup|setup-tests)\.[a-z]+|" +
        @"pytest\.ini|conftest\.py|setup\.py|setup\.cfg|pyproject\.toml|tox\.ini|noxfile\.py|" +
        @".+\.runsettings|directory\.build\.(props|targets|rsp)|directory\.packages\.props|.+\.(csproj|fsproj|vbproj|sln|slnx|targets|props)|" +
        @"global\.json|nuget\.config|makefile|gnumakefile|.+\.mk|build\.gradle(\.kts)?|settings\.gradle(\.kts)?|gradle\.properties|pom\.xml|" +
        @"cargo\.toml|build\.rs|go\.mod|\.cargo/config(\.toml)?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConfigName();

    public static bool IsBuildOrTestCommand(string command) => BuildOrTestCommand().IsMatch(command ?? string.Empty);

    /// <summary>True for a configuration, setup or build-script file, matched on its file name (any folder).</summary>
    public static bool IsConfigFile(string relativePath)
    {
        var normalized = (relativePath ?? string.Empty).Replace('\\', '/').TrimEnd('/');
        if (normalized.Length == 0) return false;
        var name = normalized[(normalized.LastIndexOf('/') + 1)..];
        return ConfigName().IsMatch(name) || normalized.EndsWith(".cargo/config.toml", StringComparison.OrdinalIgnoreCase);
    }
}
