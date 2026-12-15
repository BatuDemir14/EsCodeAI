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

    /// <summary>NTFS alternate data stream suffix of a file name: <c>::$DATA</c> or <c>:name:$DATA</c>.</summary>
    [GeneratedRegex(@"(:[^:]*)?(:\$[A-Za-z_]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex StreamSuffix();

    /// <summary>
    /// True for a configuration, setup or build-script file, by the LAST path segment of a canonical full path (or a
    /// workspace-relative one). Fails closed: an alternate-stream suffix is stripped from the last segment only, then
    /// trailing dots and spaces (Windows ignores them) and case are dropped; a last segment that still contains
    /// <c>:</c> or <c>~</c> (an 8.3 short name such as <c>JEST~1.JS</c>) counts as a configuration file.
    /// </summary>
    public static bool IsConfigFile(string path)
    {
        var normalized = (path ?? string.Empty).Replace('\\', '/').TrimEnd('/');
        if (normalized.Length == 0) return false;
        var slash = normalized.LastIndexOf('/');
        var name = Clean(normalized[(slash + 1)..]);
        var parent = slash > 0 ? normalized[..slash] : string.Empty;
        var parentName = parent[(parent.LastIndexOf('/') + 1)..].ToLowerInvariant();
        if (name.Length == 0) return false;
        if (name.Contains(':') || name.Contains('~')) return true;
        return ConfigName().IsMatch(name) || (parentName == ".cargo" && name is "config" or "config.toml");
    }

    private static string Clean(string lastSegment)
    {
        var name = lastSegment;
        var firstColon = name.IndexOf(':');
        // Only a suffix after the real name can be a stream; "a:b" without a $TYPE keeps its colon and fails closed below.
        if (firstColon > 0 && name[firstColon..].Contains("$", StringComparison.Ordinal)) name = StreamSuffix().Replace(name, string.Empty, 1, firstColon);
        return name.TrimEnd('.', ' ').ToLowerInvariant();
    }
}
