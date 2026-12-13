namespace EsCode.Application.Services;

/// <summary>
/// Decides whether a command line may be trusted on the strength of its first words alone.
/// A prefix such as <c>ls</c> or <c>dotnet build</c> says nothing about a line that also chains, pipes,
/// redirects or substitutes, so only a single simple command can match a trusted prefix. The check ignores
/// quoting on purpose: sh, PowerShell and cmd disagree on what quotes protect, so a metacharacter anywhere
/// in the line sends the command to the approval gate instead of past it.
/// </summary>
public static class ShellCommandSafety
{
    /// <summary>Chaining, background, pipe, redirection, substitution, subshell and grouping syntax.</summary>
    private static readonly char[] ShellMetaCharacters = [';', '&', '|', '>', '<', '`', '(', ')', '{', '}'];

    private static readonly string[] GitBranchListingOptions =
    [
        "-a", "--all", "-r", "--remotes", "-v", "-vv", "--verbose", "-l", "--list", "--show-current",
        "--no-color", "--color", "--no-column"
    ];

    /// <summary>Options that make <c>node --check</c> load or evaluate code instead of only parsing a file.</summary>
    private static readonly string[] NodeCodeLoadingOptions =
    [
        "-r", "--require", "--import", "--loader", "--experimental-loader", "-e", "--eval", "-p", "--print"
    ];

    /// <summary>
    /// True when the line is one command with plain arguments: no chaining (<c>;</c>, <c>&amp;&amp;</c>,
    /// <c>||</c>, <c>&amp;</c>), pipe, redirection, command substitution, subshell, grouping or line break.
    /// </summary>
    public static bool IsSingleSimpleCommand(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return false;
        }

        foreach (var c in commandLine.Trim())
        {
            if (c != '\t' && char.IsControl(c)) return false;
            if (c is '\u2028' or '\u2029' or '\u0085') return false;
            if (Array.IndexOf(ShellMetaCharacters, c) >= 0) return false;
        }

        return true;
    }

    /// <summary>
    /// True when the line is a single simple command that starts with one of <paramref name="prefixes"/> as whole
    /// words (so <c>ls</c> does not match <c>lsblk</c>) and carries no argument that turns it into a write.
    /// </summary>
    public static bool MatchesTrustedPrefix(string? commandLine, IEnumerable<string> prefixes)
    {
        if (!IsSingleSimpleCommand(commandLine))
        {
            return false;
        }

        var command = commandLine!.Trim();
        return prefixes.Any(p => StartsWithWords(command, p)) && !HasWriteCapableArguments(command);
    }

    private static bool StartsWithWords(string command, string prefix)
    {
        var words = prefix.Trim();
        if (words.Length == 0 || !command.StartsWith(words, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return command.Length == words.Length || char.IsWhiteSpace(command[words.Length]);
    }

    private static bool HasWriteCapableArguments(string command)
    {
        var tokens = command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var program = tokens[0];

        if (program.Equals("git", StringComparison.OrdinalIgnoreCase))
        {
            // `git diff|log --output=<file>` writes a file; `--ext-diff` runs a configured external program.
            if (tokens.Any(t => t.StartsWith("--output", StringComparison.OrdinalIgnoreCase) ||
                                t.Equals("--ext-diff", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            // `git branch` only lists with no argument or a listing option; anything else creates, renames or deletes.
            if (tokens.Length > 1 && tokens[1].Equals("branch", StringComparison.OrdinalIgnoreCase))
            {
                return tokens.Skip(2).Any(t => !GitBranchListingOptions.Contains(t, StringComparer.Ordinal));
            }
        }

        if (program.Equals("node", StringComparison.OrdinalIgnoreCase))
        {
            return tokens.Skip(1).Any(t => NodeCodeLoadingOptions.Any(o =>
                t.Equals(o, StringComparison.Ordinal) || t.StartsWith(o + "=", StringComparison.Ordinal)));
        }

        return false;
    }
}
