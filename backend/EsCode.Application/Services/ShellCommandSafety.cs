namespace EsCode.Application.Services;

/// <summary>
/// Decides whether a command line may skip the approval prompt on the strength of its first words.
/// This is an allowlist, not a denylist: the line is split into words, every character has to belong to a small
/// safe set, the leading words have to equal a trusted prefix, and every argument has to pass the per-program
/// argument allowlist in <see cref="TrustedCommandArguments"/>. Anything else (quotes, <c>$</c>, <c>( ) { } @</c>, backtick, <c>; &amp; | &gt; &lt;</c>,
/// line breaks, globs, non-ASCII, ':' ...) and any path that is not workspace-relative is not blocked: it simply goes through approval. The same rule is applied
/// for POSIX sh and PowerShell, because the safe set contains no character that is syntax in either shell.
/// </summary>
public static class ShellCommandSafety
{
    /// <summary>
    /// Besides ASCII letters and digits, the only characters a trusted command line may contain. No ':' (PowerShell
    /// provider and drive paths such as <c>Env:</c> or <c>HKLM:</c>), no backslash and no '~'.
    /// </summary>
    private const string SafePunctuation = "._/-=,+ ";

    /// <summary>
    /// Extra characters tolerated for prefixes the user allowlisted themselves (package specs such as
    /// <c>@scope/pkg@^1.2</c>). None of them can start a second command without a character that stays rejected.
    /// </summary>
    private const string AllowlistExtraPunctuation = "@^~:";

    /// <summary>Programs that run their arguments or input as code; never trusted, whatever the prefix list says.</summary>
    private static readonly HashSet<string> ExecutorPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "sh", "bash", "zsh", "dash", "ksh", "fish", "csh", "tcsh", "cmd", "cmd.exe", "powershell", "powershell.exe",
        "pwsh", "pwsh.exe", "iex", "invoke-expression", "invoke-command", "icm", "start-process", "saps", "start",
        "eval", "exec", "source", ".", "env", "xargs", "sudo", "doas", "su", "nohup", "time", "timeout", "command",
        "builtin", "nice", "watch", "sed", "awk", "gawk", "perl", "ruby", "php", "osascript", "ssh", "busybox"
    };

    /// <summary>
    /// True when the line consists only of words made of safe characters: one command with literal arguments in
    /// both sh and PowerShell.
    /// </summary>
    public static bool IsSingleSimpleCommand(string? commandLine) => HasOnlySafeCharacters(commandLine, string.Empty);

    /// <summary>
    /// The check for a prefix the user allowlisted: still one command with literal arguments, with the few extra
    /// characters package specifiers need.
    /// </summary>
    public static bool IsSingleSimpleCommandForUserAllowlist(string? commandLine)
        => HasOnlySafeCharacters(commandLine, AllowlistExtraPunctuation);

    /// <summary>
    /// True when the line is a single simple command whose leading words equal one of <paramref name="prefixes"/>
    /// (whole words, so <c>ls</c> does not match <c>lsblk</c>) and whose arguments are all allowlisted for that program.
    /// </summary>
    public static bool MatchesTrustedPrefix(string? commandLine, IEnumerable<string> prefixes)
    {
        if (!IsSingleSimpleCommand(commandLine))
        {
            return false;
        }

        var words = Words(commandLine!);
        if (ExecutorPrograms.Contains(words[0]) || words.Skip(1).Any(LeavesWorkspace))
        {
            return false;
        }

        return prefixes.Any(p =>
        {
            var prefix = Words(p);
            return StartsWithWords(words, prefix) && TrustedCommandArguments.AreSafe(words, prefix.Length);
        });
    }

    private static bool HasOnlySafeCharacters(string? commandLine, string extraPunctuation)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return false;
        }

        foreach (var c in commandLine.Trim())
        {
            if (!char.IsAsciiLetterOrDigit(c) && !SafePunctuation.Contains(c) && !extraPunctuation.Contains(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Only workspace-relative paths are trusted. An absolute path, a <c>..</c> segment or a <c>//host/share</c>
    /// network path (also as an option value, <c>--opt=/abs</c>) can read outside the workspace or make the
    /// machine contact a remote host, so it needs approval.
    /// </summary>
    private static bool LeavesWorkspace(string argument)
    {
        if (argument.Contains("//", StringComparison.Ordinal))
        {
            return true;
        }

        return argument.Split('=', ',').Any(value =>
            value.StartsWith('/') || value.Split('/').Any(segment => segment == ".."));
    }

    private static string[] Words(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static bool StartsWithWords(string[] words, string[] prefix)
    {
        if (prefix.Length == 0 || words.Length < prefix.Length)
        {
            return false;
        }

        for (var i = 0; i < prefix.Length; i++)
        {
            if (!words[i].Equals(prefix[i], StringComparison.OrdinalIgnoreCase)) return false;
        }

        return true;
    }
}
