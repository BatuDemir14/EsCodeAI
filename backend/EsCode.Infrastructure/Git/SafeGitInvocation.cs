using System.Diagnostics;

namespace EsCode.Infrastructure.Git;

/// <summary>
/// How the app itself runs git in a user's workspace (issue #52): the repository's own configuration is project
/// content and could make git run commands (fsmonitor, external diff, textconv, pager, ssh command, hooks). Every
/// invocation therefore overrides those settings on the command line, disables the system config and prompts, and
/// diff/log/show never use external diff or textconv drivers.
/// </summary>
internal static class SafeGitInvocation
{
    private static readonly Lazy<string> EmptyHooksDirectory = new(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "escode-git-no-hooks");
        Directory.CreateDirectory(dir);
        foreach (var file in Directory.EnumerateFileSystemEntries(dir))
        {
            // Keep it empty: anything placed there would run as a hook.
            if (Directory.Exists(file)) Directory.Delete(file, recursive: true); else File.Delete(file);
        }
        return dir;
    });

    private static readonly string[] DiffLikeCommands = ["diff", "log", "show"];

    /// <summary>The safe overrides followed by <paramref name="arguments"/> (a git command line without "git").</summary>
    public static string Arguments(string arguments)
    {
        var trimmed = arguments.TrimStart();
        var sub = trimmed.Split(' ', 2)[0];
        if (DiffLikeCommands.Contains(sub))
        {
            trimmed = sub + " --no-ext-diff --no-textconv" + trimmed[sub.Length..];
        }
        return $"-c core.fsmonitor=false -c core.untrackedCache=false -c diff.external= -c core.pager=cat " +
               $"-c \"core.hooksPath={EmptyHooksDirectory.Value}\" -c core.sshCommand=ssh --no-pager {trimmed}";
    }

    /// <summary>Environment that keeps git away from system config and interactive prompts.</summary>
    public static void Apply(ProcessStartInfo psi)
    {
        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_PAGER"] = "cat";
        psi.Environment.Remove("GIT_EXTERNAL_DIFF");
    }
}
