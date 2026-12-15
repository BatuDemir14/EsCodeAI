using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Permissions;

/// <summary>
/// Files a build or test entry point executes as configuration or setup (issue #55): package.json scripts, test runner
/// configuration and setup files (jest/vitest/pytest/conftest.py, *.runsettings, setupTests …), build scripts and
/// project files (*.csproj, Directory.Build.*, *.targets, Makefile, build.gradle, Cargo.toml/build.rs …). When the agent
/// created or changed one of them in the current turn, Auto mode asks before every command that is not provably
/// read-only until the turn ends, even when the change itself was approved: almost any command (npm install, env npm
/// test, dotnet run, make …) can end up running whatever the new configuration says.
/// </summary>
public static partial class BuildConfigFiles
{
    [GeneratedRegex(
        @"^(package\.json|tsconfig(\..+)?\.json|jsconfig\.json|(jest|vitest|vite|babel|playwright|karma|webpack|rollup|esbuild|eslint)\.config\.[a-z]+|" +
        @"karma\.conf\.[a-z]+|\.babelrc(\.[a-z]+)?|\.mocharc(\.[a-z]+)?|\.eslintrc(\.[a-z]+)?|\.npmrc|\.yarnrc(\.yml)?|" +
        @"(setuptests|test-setup|testsetup|jest\.setup|vitest\.setup|setup-tests)\.[a-z]+|" +
        @"pytest\.ini|conftest\.py|setup\.py|setup\.cfg|pyproject\.toml|tox\.ini|noxfile\.py|" +
        @".+\.runsettings|directory\.build\.(props|targets|rsp)|directory\.packages\.props|.+\.(csproj|fsproj|vbproj|sln|slnx|targets|props)|" +
        @"global\.json|nuget\.config|makefile|gnumakefile|.+\.mk|build\.gradle(\.kts)?|settings\.gradle(\.kts)?|gradle\.properties|pom\.xml|" +
        @"cargo\.toml|build\.rs|go\.mod)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConfigName();

    /// <summary>True for a configuration, setup or build-script file, matched on its file name (any folder).</summary>
    public static bool IsConfigFile(string relativePath)
    {
        // Same form as the written-file list (root: prefix, separators), then case-folded; trailing dots and spaces are
        // dropped because Windows ignores them ("package.json." is package.json).
        var normalized = AgentWrittenCode.Normalize(relativePath ?? string.Empty).ToLowerInvariant();
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(t => t.TrimEnd('.', ' ')).ToArray();
        if (segments.Length == 0) return false;
        var name = segments[^1];
        return ConfigName().IsMatch(name) || (segments.Length >= 2 && segments[^2] == ".cargo" && name is "config" or "config.toml");
    }
}
