namespace EsCode.Application.Services.Guards;

/// <summary>
/// The ONLY commands that may run without asking (issue #52), and the build/test entry points.
/// A command qualifies only when (a) the line is a single simple command made only of letters, digits and
/// <c>._/-=,+</c> and spaces (<see cref="ShellCommandSafety.IsSingleSimpleCommand"/>): no quotes, pipes, chains,
/// redirections, here-docs, substitutions, variables, globs, environment assignments or wrappers; (b) the program is a bare
/// name from the lists below (no path separator); and (c) every argument matches that program's allowlist. File and
/// path operands must be workspace-relative (no leading <c>/</c>, <c>~</c>, drive letter, <c>..</c> segment).
/// <para><b>Safe</b> (no prompt under any policy): <c>pwd</c>; <c>ls</c> with flags from <c>-a -l -h -1 -R -r -t -S -d -F</c>;
/// <c>cat</c> (<c>-n</c>); <c>head</c>/<c>tail</c> (<c>-n N</c>, <c>-N</c>); <c>wc</c> (<c>-l -w -c -m</c>); <c>grep</c> with flags from
/// <c>-r -R -n -i -l -L -c -v -w -x -E -F -H -h -o -s -I</c> and <c>--include=/--exclude=/--exclude-dir=</c>, a pattern and
/// relative paths; <c>echo</c> with plain words; <c>git status</c>/<c>git diff</c>/<c>git log</c>/<c>git show</c> with flags from
/// a fixed list (no <c>-O</c>, <c>--output</c>, <c>--ext-diff</c>, <c>--textconv</c>, <c>-c</c>, <c>--git-dir</c>, <c>--work-tree</c>,
/// <c>--exec</c>, pager options) and revision/path operands.</para>
/// <para><b>Entry points</b> (no prompt under <c>auto_build</c>/<c>auto_all</c>; asked under <c>ask</c> as before) — exact forms:
/// <c>npm test</c>, <c>npm run test</c>, <c>npm run build</c>, <c>npm run lint</c>, <c>npm run typecheck</c>; <c>dotnet build</c>/<c>dotnet test</c>
/// (+ <c>--no-build</c>, <c>--no-restore</c>, <c>--nologo</c>, <c>--filter V</c>, <c>-v/--verbosity q|quiet|m|minimal|n|normal</c>,
/// <c>-c/--configuration Debug|Release</c>, one relative project path); <c>pytest</c>/<c>python -m pytest</c>/<c>python3 -m pytest</c>
/// (+ relative paths, <c>-k V</c>, <c>-q</c>, <c>-x</c>, <c>-v</c>); <c>python -m unittest</c> (+ <c>-v</c>); <c>python -m py_compile</c>
/// + relative files; <c>node --check</c> + one relative file; <c>node --test</c> (+ relative files); <c>npx tsc --noEmit</c>;
/// <c>cargo test</c>, <c>cargo build</c>, <c>cargo check</c>; <c>go test ./...</c>, <c>go build ./...</c>, <c>go vet ./...</c>.</para>
/// </summary>
public static class StrictSafeCommands
{
    public enum Kind { NotSafe, Safe, EntryPoint }

    private const string LsFlags = "alh1RrtSdF";
    private const string GrepFlags = "rRnilLcvwxEFHhosI";

    private static readonly HashSet<string> GitDiffFlags = new(StringComparer.Ordinal)
    {
        "--stat", "--cached", "--staged", "--name-only", "--name-status", "--no-color", "--shortstat", "--numstat", "-w",
        "--ignore-all-space", "--word-diff", "--no-ext-diff", "--no-textconv", "-p", "--patch", "--summary"
    };

    private static readonly HashSet<string> GitLogFlags = new(StringComparer.Ordinal)
    {
        "--oneline", "--stat", "--graph", "--decorate", "--all", "-p", "--patch", "--name-only", "--name-status", "--no-color",
        "--reverse", "--first-parent", "--no-merges", "--shortstat", "-s", "--no-patch", "--no-ext-diff", "--no-textconv"
    };

    private static readonly string[] GitValueFlagPrefixes = ["--format=", "--pretty=", "--since=", "--until=", "--author=", "--grep=", "-U", "--max-count="];

    public static Kind Check(string? commandLine, ShellDialect dialect)
    {
        // The existing trusted-command character rule applies first: letters, digits and "._/-=,+ " only (no quotes,
        // globs, '~', ':', '#', '$', non-ASCII …), and no "//" (network paths).
        if (!ShellCommandSafety.IsSingleSimpleCommand(commandLine) || commandLine!.Contains("//", StringComparison.Ordinal)) return Kind.NotSafe;
        var parsed = ShellLexer.Parse(commandLine, dialect);
        if (!parsed.Succeeded || parsed.Segments.Count != 1 || parsed.Substitutions.Count > 0) return Kind.NotSafe;
        var segment = parsed.Segments[0];
        if (segment.Redirects.Count > 0 || segment.StdinText is not null || segment.InputFile is not null || segment.PipeSource is not null) return Kind.NotSafe;
        var words = segment.Words.Select(w => w.Text).ToList();
        if (words.Count == 0 || segment.Words.Any(w => w.IsUncertain || w.AltText is not null)) return Kind.NotSafe;
        if (words.Any(w => w.Length == 0 || w.Any(c => char.IsControl(c)))) return Kind.NotSafe;
        var program = words[0];
        if (program.Contains('/') || program.Contains('\\') || program.Contains('=')) return Kind.NotSafe;
        var args = words.Skip(1).ToList();

        if (IsSafe(program, args)) return Kind.Safe;
        return EntryPoints.Matches(program, args) ? Kind.EntryPoint : Kind.NotSafe;
    }

    private static bool IsSafe(string program, List<string> args) => program switch
    {
        "pwd" => args.Count == 0,
        "ls" => args.All(a => IsShortFlags(a, LsFlags) || IsRelativePath(a)),
        "cat" => args.All(a => a == "-n" || IsRelativePath(a)) && args.Any(a => a != "-n"),
        "head" or "tail" => HeadTail(args),
        "wc" => args.All(a => a is "-l" or "-w" or "-c" or "-m" || IsRelativePath(a)) && args.Any(a => !a.StartsWith('-')),
        "grep" => Grep(args),
        "echo" => args.All(a => !a.StartsWith('-')),
        "git" => Git(args),
        _ => false
    };

    private static bool HeadTail(List<string> args)
    {
        bool file = false;
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a == "-n" && i + 1 < args.Count && args[i + 1].All(char.IsAsciiDigit)) { i++; continue; }
            if (a.Length > 1 && a[0] == '-' && a[1..].All(char.IsAsciiDigit)) continue;
            if (!IsRelativePath(a)) return false;
            file = true;
        }
        return file;
    }

    private static bool Grep(List<string> args)
    {
        bool pattern = false;
        foreach (var a in args)
        {
            if (!pattern && a.StartsWith('-'))
            {
                if (IsShortFlags(a, GrepFlags)) continue;
                if ((a.StartsWith("--include=", StringComparison.Ordinal) || a.StartsWith("--exclude=", StringComparison.Ordinal) ||
                     a.StartsWith("--exclude-dir=", StringComparison.Ordinal)) && !a.Contains('/')) continue;
                return false;
            }
            if (!pattern) { pattern = true; continue; }
            if (!IsRelativePath(a)) return false;
        }
        return pattern;
    }

    private static bool Git(List<string> args)
    {
        if (args.Count == 0) return false;
        var flags = args[0] switch
        {
            "status" => new HashSet<string>(StringComparer.Ordinal) { "-s", "--short", "-b", "--branch", "--porcelain" },
            "diff" => GitDiffFlags,
            "log" or "show" => GitLogFlags,
            _ => null
        };
        if (flags is null) return false;

        bool afterDashes = false;
        foreach (var a in args.Skip(1))
        {
            if (afterDashes) { if (!IsRelativePath(a)) return false; continue; }
            if (a == "--") { afterDashes = true; continue; }
            if (a.StartsWith('-'))
            {
                if (flags.Contains(a)) continue;
                if (args[0] is "log" or "show" && (a.Length > 1 && a[1..].All(char.IsAsciiDigit) || GitValueFlagPrefixes.Any(p => a.StartsWith(p, StringComparison.Ordinal) && a.Length > p.Length))) continue;
                return false;
            }
            if (args[0] == "status") return false;
            if (!IsRevisionOrPath(a)) return false;
        }
        return true;
    }

    private static bool IsShortFlags(string arg, string allowed) =>
        arg.Length > 1 && arg[0] == '-' && arg[1] != '-' && arg[1..].All(allowed.Contains);

    /// <summary>A workspace-relative path: no absolute path, home, drive, stream or parent segment.</summary>
    internal static bool IsRelativePath(string arg) =>
        arg.Length > 0 && !arg.StartsWith('-') && !arg.StartsWith('/') && !arg.StartsWith('\\') && !arg.StartsWith('~') &&
        !arg.Contains(':') && arg.Replace('\\', '/').Split('/').All(s => s != "..");

    /// <summary>A revision (<c>HEAD~1</c>, <c>main..feature</c>, <c>abc123</c>, <c>HEAD:src/a.js</c>) or a relative path.</summary>
    private static bool IsRevisionOrPath(string arg)
    {
        var rev = arg.Split(':', 2)[0];
        bool revOk = rev.Length > 0 && rev.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '/' or '~' or '^' or '-') && !rev.StartsWith('-');
        var path = arg.Contains(':') ? arg.Split(':', 2)[1] : null;
        return revOk && (path is null || path.Length == 0 || IsRelativePath(path)) && !arg.Split('/').Any(s => s == "..");
    }
}
