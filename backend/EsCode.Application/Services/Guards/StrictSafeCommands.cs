namespace EsCode.Application.Services.Guards;

/// <summary>
/// The ONLY commands that may run without asking (issue #52), and the build/test entry points.
/// A command qualifies only when (a) the line is a single simple command made only of ASCII letters and digits, the
/// Turkish letters <c>çğıöşüÇĞİÖŞÜ</c>, <c>._/-=</c> and spaces, and every file operand is a plain path (see <see cref="IsPlainOperand"/>): no quotes, pipes, chains,
/// redirections, here-docs, substitutions, variables, globs, environment assignments or wrappers; (b) the program is a bare
/// name from the lists below (no path separator); and (c) every argument matches that program's allowlist. File and
/// path operands must be workspace-relative (no leading <c>/</c>, <c>~</c>, drive letter, <c>..</c> segment).
/// <para><b>Safe</b> (no prompt under any policy): <c>pwd</c>; <c>ls</c> with flags from <c>-a -l -h -1 -r -t -S -d -F</c>;
/// <c>cat</c> (<c>-n</c>); <c>head</c>/<c>tail</c> (<c>-n N</c>, <c>-N</c>); <c>wc</c> (<c>-l -w -c -m</c>); <c>grep</c> with flags from
/// <c>-n -i -l -L -c -v -w -x -E -F -H -h -o -s -I</c> (no recursion) and <c>--include=/--exclude=/--exclude-dir=</c>, a pattern
/// and file operands; <c>echo</c> with plain words. Every path operand must resolve (symlinks included) inside the
/// workspace. No recursive listing or search (a symlink could lead out), and no <c>git</c>: a repository's own
/// <c>.git/config</c> can make even <c>git status</c> run commands.</para>
/// <para>Windows (PowerShell/cmd) read commands are in <see cref="WindowsSafeCommands"/>. Environment files (<c>.env*</c>)
/// are never a safe operand.</para>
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

    private const string LsFlags = "alh1rtSdF";
    private const string GrepFlags = "nilLcvwxEFHhosI";

    /// <param name="paths">Used to prove every path operand of a safe command really lies inside the workspace (symlinks
    /// resolved); without it no command with a path operand is safe.</param>
    public static Kind Check(string? commandLine, ShellDialect dialect, PathProbe? paths = null)
    {
        // Characters first: ASCII letters and digits, the Turkish letters and "._/-= " only — no other script, mark,
        // fullwidth or modifier letter (look-alikes of protected names), no quotes, globs,
        // separators (',' ';' '+' split arguments or build arrays on Windows), '~', ':', '#', '$', '\' …, and no "//".
        if (string.IsNullOrWhiteSpace(commandLine) || !commandLine.Trim().All(IsLineCharacter) || commandLine.Contains("//", StringComparison.Ordinal)) return Kind.NotSafe;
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

        if (IsSafe(program, args) && OperandsInside(program, args, paths)) return Kind.Safe;
        if (WindowsSafeCommands.Operands(program, args, dialect) is { } windowsOperands && AllInside(windowsOperands, paths)) return Kind.Safe;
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
        _ => false
    };

    /// <summary>Every operand that names a path (and the working directory for a bare <c>ls</c>) must resolve inside the workspace.</summary>
    private static bool OperandsInside(string program, List<string> args, PathProbe? paths)
    {
        var operands = program switch
        {
            "pwd" or "echo" => [],
            "grep" => args.Where(a => !a.StartsWith('-')).Skip(1).ToList(),
            _ => args.Where(a => !a.StartsWith('-') && !a.All(char.IsAsciiDigit)).ToList()
        };
        if (program == "ls" && operands.Count == 0) operands.Add(".");
        return AllInside(operands, paths);
    }

    /// <summary>
    /// Every operand resolves inside the workspace and none falls under any protection rule (fail closed: <c>.env*</c>
    /// in any spelling, a path that cannot be normalised safely — trailing dots/spaces, streams, short names —, git
    /// internals, lock files …). The working-directory default <c>.</c> of a bare listing is not a user operand.
    /// </summary>
    private static bool AllInside(List<string> operands, PathProbe? paths)
    {
        if (operands.Count == 0) return true;
        if (operands.Any(o => o != "." && !IsPlainOperand(o))) return false;
        return paths?.IsInsideWorkspace is { } inside && operands.All(inside);
    }

    /// <summary>The Turkish letters allowed in safe command lines besides ASCII (anything else, look-alikes included, asks).</summary>
    private const string TurkishLetters = "çğıöşüÇĞİÖŞÜ";

    private static bool IsLineCharacter(char c) =>
        char.IsAsciiLetterOrDigit(c) || TurkishLetters.Contains(c) || c is '.' or '_' or '/' or '-' or '=' or ' ';

    /// <summary>Path segments of ASCII letters, digits, Turkish letters and "._-", separated by '/', not starting with '-' or '/'.</summary>
    private static readonly System.Text.RegularExpressions.Regex OperandPattern = new(
        @"^(?![-/])[A-Za-z0-9çğıöşüÇĞİÖŞÜ._-]+(/[A-Za-z0-9çğıöşüÇĞİÖŞÜ._-]+)*/?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// A file operand that can only name itself and falls under no protection rule: no wildcard (<c>* ? [ ] { }</c>,
    /// which could expand to <c>.env</c>), no <c>:</c> or <c>~</c>, and no rule for the operand as written or with every
    /// segment normalised (<c>\</c> → <c>/</c>, trailing dots/spaces stripped per segment).
    /// </summary>
    private static bool IsPlainOperand(string operand)
    {
        if (!OperandPattern.IsMatch(operand) || operand.IndexOfAny(['*', '?', '[', ']', '{', '}', ':', '~']) >= 0) return false;
        var normalized = string.Join('/', operand.Replace('\\', '/').Split('/').Select(segment => segment is "." or ".." ? segment : segment.TrimEnd('.', ' ')));
        return ProtectedPaths.RuleFor(operand) is null && ProtectedPaths.RuleFor(normalized) is null;
    }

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

    private static bool IsShortFlags(string arg, string allowed) =>
        arg.Length > 1 && arg[0] == '-' && arg[1] != '-' && arg[1..].All(allowed.Contains);

    /// <summary>A workspace-relative path: no absolute path, home, drive, stream or parent segment.</summary>
    internal static bool IsRelativePath(string arg) =>
        arg.Length > 0 && !arg.StartsWith('-') && !arg.StartsWith('/') && !arg.StartsWith('\\') && !arg.StartsWith('~') &&
        !arg.Contains(':') && arg.Replace('\\', '/').Split('/').All(s => s != "..");
}
