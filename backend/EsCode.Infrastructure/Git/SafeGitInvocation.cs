using System.Diagnostics;
using System.Text;

namespace EsCode.Infrastructure.Git;

/// <summary>
/// How the app itself runs git in a user's workspace (issue #52). The repository's own configuration and attributes
/// are project content and could make git run commands.
/// <list type="bullet">
/// <item><see cref="GitInvocationKind.Hardened"/> (reads, the agent's git tools, background work): no system or global
/// config (<c>GIT_CONFIG_NOSYSTEM</c>, <c>GIT_CONFIG_GLOBAL</c> = a private file holding only the harmless settings of the
/// user's system/global config, see <see cref="GitUserSettingsSnapshot"/>; <c>GIT_ATTR_NOSYSTEM</c>,
/// <c>core.attributesFile</c> = that file); every command-valued key of the repository config and every filter driver
/// named in its attribute files is overridden (see <see cref="GitConfigScanner"/>; includes refuse the call); fsmonitor,
/// external diff, pager, ssh command and hooks are neutralised (<c>core.hooksPath=/dev/null</c>, a private empty folder
/// on Windows); diff/log/show get <c>--no-ext-diff --no-textconv</c>.</item>
/// <item><see cref="GitInvocationKind.UserWrite"/> (a write the human started from the Git panel): the user's normal
/// config and the repository's hooks, like normal git; fsmonitor, external diff and pager stay neutralised.</item>
/// </list>
/// Both pin <c>GIT_DIR</c>/<c>GIT_WORK_TREE</c> to the repository found by <see cref="GitRepositoryLocator"/> and set
/// <c>safe.bareRepository=explicit</c>, so a nested fake git directory cannot be discovered.
/// </summary>
internal static class SafeGitInvocation
{
    /// <summary>A private folder of this process (created 0700 by <see cref="Directory.CreateTempSubdirectory"/>).</summary>
    private static readonly Lazy<string> PrivateDirectory = new(() =>
    {
        var dir = Directory.CreateTempSubdirectory("escode-git-").FullName;
        File.WriteAllText(Path.Combine(dir, "empty-config"), string.Empty);
        Directory.CreateDirectory(Path.Combine(dir, "no-hooks"));
        return dir;
    });

    private static readonly string[] DiffLikeCommands = ["diff", "log", "show"];

    /// <summary>
    /// Test seam: extra environment for <see cref="GitInvocationKind.UserWrite"/> calls of the current async flow only
    /// (e.g. an isolated <c>GIT_CONFIG_GLOBAL</c>), so a test does not depend on the machine's global git config and
    /// does not affect tests running in parallel. Never set in production.
    /// </summary>
    internal static readonly AsyncLocal<IReadOnlyDictionary<string, string>?> UserWriteEnvironmentForTests = new();

    public static string EmptyConfigFile => Path.Combine(PrivateDirectory.Value, "empty-config");

    /// <summary>Where hooks are looked up for hardened calls: a path that cannot hold hooks.</summary>
    public static string NoHooksPath => OperatingSystem.IsWindows() ? Path.Combine(PrivateDirectory.Value, "no-hooks") : "/dev/null";

    /// <summary>
    /// The start info for a git call, or a refusal message when a hardened call must not run (no repository, an
    /// include in the repository config, an unreadable config).
    /// </summary>
    public static (ProcessStartInfo? Info, string? Refusal) Create(string workingDir, string arguments, GitInvocationKind kind)
    {
        var repo = GitRepositoryLocator.Find(workingDir);
        // core.quotePath=false: non-ASCII names (e.g. Turkish) come back as written, not octal-escaped.
        string? userSettings = null;
        var configs = new List<string> { "core.fsmonitor=false", "core.untrackedCache=false", "diff.external=", "core.pager=cat", "safe.bareRepository=explicit", "core.quotePath=false" };
        if (kind == GitInvocationKind.Hardened)
        {
            if (repo is null) return (null, "fatal: not a git repository (EsCode found no repository for this folder)");
            userSettings = GitUserSettingsSnapshot.ConfigFile(PrivateDirectory.Value, EmptyConfigFile);
            var scan = GitConfigScanner.Scan(repo, EmptyConfigFile, keepLfsClean: GitUserSettingsSnapshot.KeepsLfsClean(userSettings));
            if (scan.Refusal is not null) return (null, scan.Refusal);
            // Repository overrides first: the fixed values below win for the keys both set.
            configs.InsertRange(0, scan.Overrides);
            configs.Add($"core.hooksPath={NoHooksPath}");
            configs.Add("core.sshCommand=ssh");
            configs.Add($"core.attributesFile={EmptyConfigFile}");
        }

        var trimmed = arguments.TrimStart();
        var sub = trimmed.Split(' ', 2)[0];
        if (DiffLikeCommands.Contains(sub)) trimmed = sub + " --no-ext-diff --no-textconv" + trimmed[sub.Length..];

        var psi = new ProcessStartInfo
        {
            FileName = "git",
            Arguments = string.Join(' ', configs.Select(c => "-c " + Quote(c))) + " --no-pager " + trimmed,
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_PAGER"] = "cat";
        psi.Environment.Remove("GIT_EXTERNAL_DIFF");
        if (repo is not null)
        {
            psi.Environment["GIT_DIR"] = repo.GitDir;
            psi.Environment["GIT_WORK_TREE"] = repo.WorkTree;
        }
        if (kind == GitInvocationKind.UserWrite && UserWriteEnvironmentForTests.Value is { } extra)
        {
            foreach (var (key, value) in extra) psi.Environment[key] = value;
        }
        if (kind == GitInvocationKind.Hardened)
        {
            psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            // The harmless part of the user's system/global config (line endings, safe.directory…), see GitUserSettingsSnapshot.
            psi.Environment["GIT_CONFIG_GLOBAL"] = userSettings ?? EmptyConfigFile;
            psi.Environment["GIT_ATTR_NOSYSTEM"] = "1";
        }
        return (psi, null);
    }

    /// <summary>One argument for <see cref="ProcessStartInfo.Arguments"/>; values never contain quotes or backslashes before a quote.</summary>
    private static string Quote(string value) => value.Any(char.IsWhiteSpace) ? "\"" + value + "\"" : value;
}
