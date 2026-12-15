using System.Diagnostics;
using System.Text;

namespace EsCode.Infrastructure.Git;

/// <summary>
/// Reads a repository's own config files (<c>git config --file … --list --null</c>: reads, never follows includes, never
/// runs anything) and its attribute files, and returns the <c>-c key=</c> overrides that neutralise every command-valued
/// key before a hardened git call (issue #52). Keys are matched with section and variable lower-cased and the
/// subsection kept as written (git subsections are case-sensitive), and overridden exactly as git printed them.
/// Every <c>filter.&lt;name&gt;</c> subsection found in the config (git-lfs included) gets empty clean/smudge/process and
/// <c>required=false</c>: reads never need filters. Includes (config the app cannot see), an unusual subsection name or
/// an unreadable config make the read refuse instead of run.
/// </summary>
internal static class GitConfigScanner
{
    public sealed record Result(IReadOnlyList<string> Overrides, string? Refusal);

    private static readonly string[] CommandSuffixes =
    [
        ".command", ".cmd", ".clean", ".smudge", ".process", ".program", ".helper", ".driver", ".textconv",
        ".sshcommand", ".askpass", ".editor", ".pager"
    ];

    private static readonly string[] CommandPrefixes = ["alias.", "gpg.", "credential.", "pager."];

    private static readonly string[] CommandKeys = ["core.fsmonitor", "core.hookspath", "sequence.editor", "core.gitproxy", "diff.external"];

    /// <param name="keepLfsClean">The hardened global config keeps the standard git-lfs clean filter
    /// (<see cref="GitUserSettingsSnapshot"/>): the <c>lfs</c> name used by the attribute files is then not neutralised,
    /// unless the repository config itself defines <c>filter.lfs</c>.</param>
    public static Result Scan(GitRepositoryLocation repo, string emptyConfigFile, bool keepLfsClean = false)
    {
        var overrides = new List<string>();
        var filters = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in new[] { Path.Combine(repo.CommonDir, "config"), Path.Combine(repo.GitDir, "config.worktree") }.Distinct())
        {
            if (!File.Exists(file)) continue;
            var keys = ReadKeys(file, emptyConfigFile);
            if (keys is null) return new Result([], $"EsCode: the repository config '{file}' could not be read safely; git was not run.");
            foreach (var key in keys)
            {
                // git prints section and variable in lower case and the subsection exactly as written (it is case-sensitive).
                var lower = MatchForm(key);
                if (lower.StartsWith("include.", StringComparison.Ordinal) || lower.StartsWith("includeif.", StringComparison.Ordinal))
                {
                    return new Result([], "EsCode: the repository config includes other config files (include.path/includeIf); " +
                                          "for safety the app does not run git on it automatically. Run git yourself in a terminal.");
                }
                if (lower.StartsWith("filter.", StringComparison.Ordinal))
                {
                    // Reads never need filters (e.g. git-lfs): neutralise every filter subsection found here, spelled
                    // exactly as git printed it (subsections are case-sensitive).
                    var name = Subsection(key);
                    if (name.Length == 0 || !IsPlainSubsection(name)) return new Result([], $"EsCode: unusual repository config key '{key}'; git was not run.");
                    filters.Add(name);
                    continue;
                }
                if (IsCommandValued(lower))
                {
                    var subsection = Subsection(key);
                    if (!IsPlainSubsection(key) || !IsPlainSubsection(subsection))
                    {
                        return new Result([], $"EsCode: unusual repository config key '{key}'; git was not run.");
                    }
                    overrides.Add($"{key}=");
                }
            }
        }

        // Every filter defined in the repository config, plus (defense in depth) every name the attribute files use.
        var definedByRepository = filters.Contains("lfs");
        filters.UnionWith(FilterNames(repo));
        if (keepLfsClean && !definedByRepository) filters.Remove("lfs");
        foreach (var name in filters)
        {
            overrides.Add($"filter.{name}.required=false");
            overrides.Add($"filter.{name}.clean=");
            overrides.Add($"filter.{name}.smudge=");
            overrides.Add($"filter.{name}.process=");
        }
        return new Result(overrides, null);
    }

    /// <summary>False for text that cannot be passed safely as a <c>-c</c> key: '=', whitespace, quotes, backslash, control characters.</summary>
    private static bool IsPlainSubsection(string text) =>
        !text.Any(c => c is '=' or '"' or '\'' or '\\' || char.IsWhiteSpace(c) || char.IsControl(c));

    /// <summary>The key with section and variable lower-cased and the subsection kept as written, for matching.</summary>
    private static string MatchForm(string key)
    {
        int first = key.IndexOf('.');
        int last = key.LastIndexOf('.');
        if (first < 0) return key.ToLowerInvariant();
        if (first == last) return key.ToLowerInvariant();
        return key[..first].ToLowerInvariant() + key[first..last] + key[last..].ToLowerInvariant();
    }

    private static string Subsection(string key)
    {
        int first = key.IndexOf('.');
        int last = key.LastIndexOf('.');
        return first >= 0 && last > first ? key[(first + 1)..last] : string.Empty;
    }

    private static bool IsCommandValued(string key) =>
        CommandSuffixes.Any(s => key.EndsWith(s, StringComparison.Ordinal)) ||
        CommandPrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal)) ||
        CommandKeys.Contains(key);

    /// <summary>Filter driver names used by the repository's attribute files (root <c>.gitattributes</c>, <c>info/attributes</c>).</summary>
    private static HashSet<string> FilterNames(GitRepositoryLocation repo)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in new[] { Path.Combine(repo.WorkTree, ".gitattributes"), Path.Combine(repo.CommonDir, "info", "attributes") })
        {
            if (!File.Exists(file)) continue;
            foreach (var token in File.ReadAllText(file).Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.StartsWith("filter=", StringComparison.Ordinal) && token.Length > 7 && token[7..].All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.'))
                {
                    names.Add(token[7..]);
                }
            }
        }
        return names;
    }

    private static List<string>? ReadKeys(string configFile, string emptyConfigFile)
    {
        var psi = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(emptyConfigFile)!
        };
        foreach (var argument in new[] { "config", "--file", configFile, "--list", "--null" }) psi.ArgumentList.Add(argument);
        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        psi.Environment["GIT_CONFIG_GLOBAL"] = emptyConfigFile;
        psi.Environment.Remove("GIT_DIR");
        try
        {
            using var process = Process.Start(psi);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0) return null;
            // Entries are "key\nvalue\0" (or "key\0" for a key without value).
            return output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('\n', 2)[0]).ToList();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
