using System.Text.RegularExpressions;

namespace EsCode.Application.Services;

/// <summary>
/// Per-program argument allowlist for commands that may skip the approval prompt. A word that does not start with
/// <c>-</c> is a plain path or name; a word that does is accepted only if that program's policy lists it. A program
/// without a policy gets no options at all. Unknown options are not errors: the command just needs approval.
/// </summary>
public static partial class TrustedCommandArguments
{
    private static readonly StringComparer Exact = StringComparer.Ordinal;
    private static readonly StringComparer AnyCase = StringComparer.OrdinalIgnoreCase;

    private static readonly HashSet<string> NoOptions = new(Exact);

    /// <summary>PowerShell Get-ChildItem (also behind its <c>ls</c> / <c>dir</c> aliases).</summary>
    private static readonly HashSet<string> ListOptions = new(AnyCase)
    {
        "-Recurse", "-Force", "-Name", "-File", "-Directory", "-Hidden", "-Path", "-LiteralPath", "-Filter", "-Depth"
    };

    /// <summary>POSIX <c>cat -n/-b</c> and PowerShell Get-Content (also behind <c>cat</c> / <c>type</c>).</summary>
    private static readonly HashSet<string> ReadOptions = new(AnyCase)
    {
        "-n", "-b", "-Raw", "-Path", "-LiteralPath", "-TotalCount", "-Head", "-First", "-Tail", "-Last"
    };

    private static readonly HashSet<string> EchoOptions = new(AnyCase) { "-n", "-e", "-InputObject", "-NoEnumerate" };

    private static readonly HashSet<string> DotnetInfoCommands = new(Exact) { "--info", "--version", "--list-sdks" };

    private static readonly HashSet<string> DotnetBuildOptions = new(Exact)
    {
        "--nologo", "--no-restore", "--no-build", "--no-incremental", "--no-dependencies",
        "-c", "--configuration", "-v", "--verbosity", "-f", "--framework", "--filter"
    };

    private static readonly HashSet<string> TscOptions = new(Exact)
    {
        "--noEmit", "-p", "--project", "--pretty", "--skipLibCheck", "--strict"
    };

    private static readonly HashSet<string> PytestOptions = new(Exact)
    {
        "-q", "-v", "-vv", "-x", "-s", "-l", "-k", "-m", "--tb", "--maxfail", "--lf", "--ff", "--co", "--collect-only"
    };

    private static readonly HashSet<string> GitStatusOptions = new(Exact)
    {
        "-s", "--short", "-b", "--branch", "--porcelain", "--long", "-v", "-u", "-uno", "-uall", "-unormal",
        "--untracked-files", "--ignored", "--show-stash", "--"
    };

    private static readonly HashSet<string> GitDiffOptions = new(Exact)
    {
        "--stat", "--shortstat", "--numstat", "--summary", "--name-only", "--name-status", "--cached", "--staged",
        "-p", "--patch", "-w", "-b", "--word-diff", "--check", "--color", "--no-color", "--no-ext-diff",
        "--no-textconv", "--"
    };

    private static readonly HashSet<string> GitLogOptions = new(Exact)
    {
        "--oneline", "-n", "--max-count", "--graph", "--all", "--decorate", "--abbrev-commit", "--no-merges",
        "--merges", "--follow", "--reverse", "--since", "--until", "--author", "--date", "--pretty", "--format"
    };

    private static readonly HashSet<string> GitBranchOptions = new(Exact)
    {
        "-a", "--all", "-r", "--remotes", "-v", "-vv", "--verbose", "-l", "--list", "--show-current",
        "--no-color", "--color", "--no-column"
    };

    /// <summary>POSIX <c>ls</c> short-option clusters such as <c>-la</c>; none of these letters writes anything.</summary>
    [GeneratedRegex("^-[aAlhRrtSdF1]+$")]
    private static partial Regex LsShortOptions();

    /// <summary><c>git log -5</c>.</summary>
    [GeneratedRegex("^-[0-9]+$")]
    private static partial Regex CountOption();

    /// <summary>
    /// True when every word of <paramref name="words"/> after the program name is acceptable for that program.
    /// <paramref name="prefixLength"/> is the number of leading words that matched the trusted prefix.
    /// </summary>
    public static bool AreSafe(string[] words, int prefixLength)
    {
        var args = words[1..];
        var afterPrefix = words[prefixLength..];

        return words[0].ToLowerInvariant() switch
        {
            "ls" => args.All(a => IsPlain(a) || LsShortOptions().IsMatch(a) || ListOptions.Contains(a)),
            "get-childitem" => OnlyListed(args, ListOptions),
            // A leading '/' (cmd `dir /s`, MSBuild `/p:`) never gets here: ShellCommandSafety rejects absolute paths.
            "dir" => OnlyListed(args, ListOptions),
            "cat" or "type" or "get-content" => OnlyListed(args, ReadOptions),
            "echo" or "write-output" => OnlyListed(args, EchoOptions),
            "git" => GitArgumentsAreSafe(args),
            "dotnet" => DotnetArgumentsAreSafe(args),
            // Extra words after an npm script name are handed to the script, so nothing may follow the prefix.
            "npm" => afterPrefix.Length == 0,
            "npx" => args.Length >= 2 && args[0] == "tsc" && args.Contains("--noEmit") && OnlyListed(args[1..], TscOptions),
            "node" => IsExactly(args, "-v") || IsExactly(args, "--version") ||
                      (args.Length >= 1 && args[0] == "--check" && args[1..].All(IsPlain)),
            "python" or "python3" => IsExactly(args, "--version") ||
                                     (args.Length >= 2 && args[0] == "-m" && args[1] == "py_compile" && args[2..].All(IsPlain)),
            "pytest" => OnlyListed(args, PytestOptions),
            _ => OnlyListed(afterPrefix, NoOptions)
        };
    }

    private static bool GitArgumentsAreSafe(string[] args)
    {
        // The word after `git` must be a read-only subcommand: that rules out global options (-c, -C,
        // --exec-path, --git-dir, ...) and aliases, which can both run arbitrary programs.
        if (args.Length == 0)
        {
            return false;
        }

        var rest = args[1..];
        return args[0] switch
        {
            "status" => OnlyListed(rest, GitStatusOptions),
            "diff" => OnlyListed(rest, GitDiffOptions),
            "log" => rest.All(a => IsPlain(a) || CountOption().IsMatch(a) || IsListed(a, GitLogOptions) || IsListed(a, GitDiffOptions)),
            "show" => rest.All(a => IsPlain(a) || IsListed(a, GitLogOptions) || IsListed(a, GitDiffOptions)),
            // `git branch <name>` creates a branch, so not even plain words are allowed here.
            "branch" => rest.All(GitBranchOptions.Contains),
            _ => false
        };
    }

    private static bool DotnetArgumentsAreSafe(string[] args)
    {
        if (args.Length == 1 && DotnetInfoCommands.Contains(args[0]))
        {
            return true;
        }

        return args.Length >= 1 && args[0] is "build" or "test" && OnlyListed(args[1..], DotnetBuildOptions);
    }

    private static bool OnlyListed(IEnumerable<string> args, HashSet<string> options)
        => args.All(a => IsPlain(a) || IsListed(a, options));

    /// <summary>Accepts <c>--option</c> and <c>--option=value</c> when <c>--option</c> is listed.</summary>
    private static bool IsListed(string argument, HashSet<string> options)
    {
        var equals = argument.IndexOf('=');
        return options.Contains(equals > 0 ? argument[..equals] : argument);
    }

    private static bool IsPlain(string argument) => !argument.StartsWith('-');

    private static bool IsExactly(string[] args, string only) => args.Length == 1 && args[0] == only;
}
