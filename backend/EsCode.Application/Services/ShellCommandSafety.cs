namespace EsCode.Application.Services;

/// <summary>
/// Decides whether a command line may skip the approval prompt on the strength of its first words.
/// This is an allowlist, not a denylist: the line is split into words, every character has to belong to a small
/// safe set, the leading words have to equal a trusted prefix, and no argument may turn the program into a
/// writer or an executor. Anything else (quotes, <c>$</c>, <c>( ) { } @</c>, backtick, <c>; &amp; | &gt; &lt;</c>,
/// line breaks, globs, non-ASCII, ...) is not blocked: it simply goes through approval. The same rule is applied
/// for POSIX sh and PowerShell, because the safe set contains no character that is syntax in either shell.
/// </summary>
public static class ShellCommandSafety
{
    /// <summary>Besides ASCII letters and digits, the only characters a trusted command line may contain.</summary>
    private const string SafePunctuation = "._/-=:,+ ";

    /// <summary>
    /// Extra characters tolerated for prefixes the user allowlisted themselves (package specs such as
    /// <c>@scope/pkg@^1.2</c>). None of them can start a second command without a character that stays rejected.
    /// </summary>
    private const string AllowlistExtraPunctuation = "@^~";

    /// <summary>Programs that run their arguments or input as code; never trusted, whatever the prefix list says.</summary>
    private static readonly HashSet<string> ExecutorPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "sh", "bash", "zsh", "dash", "ksh", "fish", "csh", "tcsh", "cmd", "cmd.exe", "powershell", "powershell.exe",
        "pwsh", "pwsh.exe", "iex", "invoke-expression", "invoke-command", "icm", "start-process", "saps", "start",
        "eval", "exec", "source", ".", "env", "xargs", "sudo", "doas", "su", "nohup", "time", "timeout", "command",
        "builtin", "nice", "watch", "sed", "awk", "gawk", "perl", "ruby", "php", "osascript", "ssh", "busybox"
    };

    private static readonly HashSet<string> GitReadOnlySubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "status", "diff", "log", "branch", "show", "rev-parse", "ls-files", "describe", "blame", "shortlog"
    };

    private static readonly string[] GitBranchListingOptions =
    [
        "-a", "--all", "-r", "--remotes", "-v", "-vv", "--verbose", "-l", "--list", "--show-current",
        "--no-color", "--color", "--no-column"
    ];

    /// <summary>Git options that write a file or run a configured external program.</summary>
    private static readonly string[] GitWriteOrExecOptions = ["--output", "--ext-diff", "--textconv", "--open-files-in-pager"];

    /// <summary><c>find</c> actions that delete, write or execute.</summary>
    private static readonly string[] FindWriteOrExecActions =
    [
        "-exec", "-execdir", "-ok", "-okdir", "-delete", "-fprint", "-fprint0", "-fprintf", "-fls"
    ];

    /// <summary>Options that make <c>node --check</c> load or evaluate code instead of only parsing a file.</summary>
    private static readonly string[] NodeCodeLoadingOptions =
    [
        "-r", "--require", "--import", "--loader", "--experimental-loader", "-e", "--eval", "-p", "--print"
    ];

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
    /// (whole words, so <c>ls</c> does not match <c>lsblk</c>) and no argument makes the program write or execute.
    /// </summary>
    public static bool MatchesTrustedPrefix(string? commandLine, IEnumerable<string> prefixes)
    {
        if (!IsSingleSimpleCommand(commandLine))
        {
            return false;
        }

        var words = Words(commandLine!);
        return prefixes.Any(p => StartsWithWords(words, Words(p))) && !CanWriteOrExecute(words);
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

    private static bool CanWriteOrExecute(string[] words)
    {
        var program = words[0];
        var args = words.Skip(1).ToArray();

        if (ExecutorPrograms.Contains(program))
        {
            return true;
        }

        if (program.Equals("git", StringComparison.OrdinalIgnoreCase))
        {
            return GitCanWriteOrExecute(args);
        }

        if (program.Equals("find", StringComparison.OrdinalIgnoreCase))
        {
            return args.Any(a => FindWriteOrExecActions.Contains(a, StringComparer.OrdinalIgnoreCase));
        }

        if (program.Equals("node", StringComparison.OrdinalIgnoreCase))
        {
            return args.Any(a => HasOption(a, NodeCodeLoadingOptions));
        }

        return false;
    }

    private static bool GitCanWriteOrExecute(string[] args)
    {
        // The word after `git` must be a read-only subcommand. That rules out global options (`-c`, `-C`,
        // `--exec-path`, `--git-dir`, ...) and aliases, which can both run arbitrary programs.
        if (args.Length == 0 || !GitReadOnlySubcommands.Contains(args[0]))
        {
            return true;
        }

        if (args.Skip(1).Any(a => HasOption(a, GitWriteOrExecOptions) ||
                                  a.StartsWith("--output", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        // `git branch` only lists with no argument or a listing option; anything else creates, renames or deletes.
        return args[0].Equals("branch", StringComparison.OrdinalIgnoreCase) &&
               args.Skip(1).Any(a => !GitBranchListingOptions.Contains(a, StringComparer.Ordinal));
    }

    private static bool HasOption(string argument, string[] options)
        => options.Any(o => argument.Equals(o, StringComparison.Ordinal) ||
                            argument.StartsWith(o + "=", StringComparison.Ordinal));
}
