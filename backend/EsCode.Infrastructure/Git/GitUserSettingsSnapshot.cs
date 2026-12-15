using System.Diagnostics;
using System.Text;

namespace EsCode.Infrastructure.Git;

/// <summary>
/// The harmless part of the user's own git configuration (system + global), for hardened git calls. Hardened calls do
/// not read the system or global config, because those can name commands. But some of their settings change what git
/// reports: on Windows the Git installer puts <c>core.autocrlf=true</c> in the system config, and without it every
/// file checked out with CRLF line endings shows as changed (the whole file removed and added again). This class
/// copies only an allow-list of settings that never run anything (line endings, file-system behaviour,
/// <c>safe.directory</c>) into a private config file that hardened calls use as their global config, so the
/// repository's own config still wins as in normal git. The standard git-lfs clean filter is kept too (its fixed
/// command, never a smudge/process command), so LFS files are not reported as changed.
/// </summary>
internal static class GitUserSettingsSnapshot
{
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(30);
    private static readonly object Gate = new();
    private static DateTime BuiltAtUtc = DateTime.MinValue;
    private static string? CachedFile;

    /// <summary>Settings copied as they are; none of them names a command.</summary>
    internal static readonly HashSet<string> AllowedKeys = new(StringComparer.Ordinal)
    {
        "core.autocrlf", "core.eol", "core.safecrlf", "core.ignorecase", "core.filemode", "core.symlinks",
        "core.longpaths", "core.precomposeunicode", "core.protectntfs", "core.protecthfs", "core.checkstat",
        "core.trustctime", "core.splitindex", "status.showuntrackedfiles", "status.renames", "diff.renames",
        "i18n.commitencoding", "i18n.logoutputencoding", "init.defaultbranch", "safe.directory"
    };

    /// <summary>The git-lfs clean filter as git-lfs itself installs it; any other value is not copied.</summary>
    internal const string LfsCleanCommand = "git-lfs clean -- %f";

    /// <summary>
    /// Path of the private config file holding the allowed settings, rebuilt at most every 30 seconds. Falls back to the
    /// empty config file when the user's config cannot be read.
    /// </summary>
    public static string ConfigFile(string privateDirectory, string emptyConfigFile)
    {
        if (SourceForTests.Value is { } testEntries)
        {
            var testFile = Path.Combine(privateDirectory, $"user-settings-test-{Guid.NewGuid():N}");
            File.WriteAllText(testFile, Render(testEntries), new UTF8Encoding(false));
            return testFile;
        }
        lock (Gate)
        {
            if (CachedFile is not null && DateTime.UtcNow - BuiltAtUtc < RefreshAfter) return CachedFile;
            try
            {
                var entries = new List<(string Key, string Value)>();
                entries.AddRange(Read("--system", privateDirectory));
                entries.AddRange(Read("--global", privateDirectory));
                var path = Path.Combine(privateDirectory, "user-settings");
                var temp = path + ".tmp";
                File.WriteAllText(temp, Render(entries), new UTF8Encoding(false));
                File.Move(temp, path, overwrite: true);
                CachedFile = path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                CachedFile = emptyConfigFile;
            }
            BuiltAtUtc = DateTime.UtcNow;
            return CachedFile;
        }
    }

    /// <summary>True when the hardened config keeps the standard git-lfs clean filter (so its name is not neutralised).</summary>
    public static bool KeepsLfsClean(string configFile) =>
        File.Exists(configFile) && File.ReadAllText(configFile).Contains("[filter \"lfs\"]", StringComparison.Ordinal);

    /// <summary>
    /// Test seam: the system/global entries to use for the current async flow only, instead of the machine's config, so
    /// a test does not depend on the machine and does not affect tests running in parallel. Never set in production.
    /// </summary>
    internal static readonly AsyncLocal<IReadOnlyList<(string Key, string Value)>?> SourceForTests = new();

    /// <summary>The config text for the allowed entries (later entries win, as in git: global after system).</summary>
    internal static string Render(IEnumerable<(string Key, string Value)> entries)
    {
        var sb = new StringBuilder();
        var lfsClean = false;
        var lines = new List<(string Section, string Name, string Value)>();
        foreach (var (rawKey, value) in entries)
        {
            var key = rawKey.ToLowerInvariant();
            if (value.Contains('\n') || value.Contains('\r') || value.Contains('\0')) continue;
            if (key == "filter.lfs.clean")
            {
                lfsClean = value == LfsCleanCommand;
                continue;
            }
            if (!AllowedKeys.Contains(key)) continue;
            var dot = key.IndexOf('.');
            lines.Add((key[..dot], key[(dot + 1)..], value));
        }

        foreach (var group in lines.GroupBy(l => l.Section))
        {
            sb.Append('[').Append(group.Key).Append("]\n");
            foreach (var (_, name, value) in group) sb.Append('\t').Append(name).Append(" = ").Append(Quote(value)).Append('\n');
        }
        if (lfsClean)
        {
            // Only the clean side: reads never download (smudge) or run the long-running process.
            sb.Append("[filter \"lfs\"]\n\tclean = ").Append(Quote(LfsCleanCommand)).Append("\n\trequired = false\n");
        }
        return sb.ToString();
    }

    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>The entries of one config scope (<c>--system</c> or <c>--global</c>), read without a repository.</summary>
    private static List<(string Key, string Value)> Read(string scope, string privateDirectory)
    {
        var psi = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = privateDirectory
        };
        foreach (var argument in new[] { "config", scope, "--includes", "--list", "--null" }) psi.ArgumentList.Add(argument);
        foreach (var key in psi.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            // Keep only the variables that say where the user's own config lives.
            if (key is not ("GIT_CONFIG_GLOBAL" or "GIT_CONFIG_SYSTEM" or "GIT_CONFIG_NOSYSTEM")) psi.Environment.Remove(key);
        }
        // Never read a repository's config here (the working directory is the app's private folder).
        psi.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(privateDirectory) ?? privateDirectory;

        using var process = Process.Start(psi);
        if (process is null) return [];
        var stdErr = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        if (!process.WaitForExit(5000))
        {
            process.Kill(entireProcessTree: true);
            return [];
        }
        _ = stdErr.Result;
        // Exit code 1 means "no such file" (no global config): nothing to copy.
        if (process.ExitCode != 0) return [];
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Split('\n', 2))
            .Select(p => (p[0], p.Length > 1 ? p[1] : "true"))
            .ToList();
    }
}
