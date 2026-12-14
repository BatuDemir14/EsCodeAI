namespace EsCode.Application.Services.Guards;

/// <summary>
/// Decides whether a terminal command line deletes, moves or overwrites files (issue #52), for POSIX shells,
/// PowerShell and cmd alike. Every simple command of the line is checked (<c>&amp;&amp;</c>, <c>;</c>, <c>|</c> chains,
/// subshells, command substitutions), wrappers are looked through (<c>sudo</c>, <c>env</c>, <c>xargs</c>, <c>npx</c>,
/// <c>sh -c</c>, <c>bash -c</c>, <c>powershell -Command</c>, <c>cmd /c</c>, <c>eval</c>, <c>Invoke-Expression</c>),
/// and output redirections are checked against the file system. When a line cannot be parsed, or what it would
/// touch cannot be known (variables, wildcards as a target, a script fed to a shell on stdin), it counts as
/// destructive: a wrong "yes" only costs one question, a wrong "no" can cost the user's files.
/// Known gaps (not classified): scripts run from a file (<c>bash clean.sh</c>, <c>npm run clean</c>, <c>make clean</c>),
/// shell aliases and functions, and programs that delete as a side effect of their own logic.
/// </summary>
public static class DestructiveCommandClassifier
{
    private const int MaxDepth = 6;

    private static readonly HashSet<string> PassThroughWrappers = new(StringComparer.OrdinalIgnoreCase)
    {
        "sudo", "doas", "nohup", "time", "nice", "ionice", "stdbuf", "env", "builtin", "exec", "timeout",
        "chronic", "caffeinate", "call", "start", "start-process", "saps", "command", "watch", "unbuffer"
    };

    private static readonly HashSet<string> Shells = new(StringComparer.OrdinalIgnoreCase)
    {
        "sh", "bash", "zsh", "dash", "ksh", "mksh", "ash", "fish", "csh", "tcsh"
    };

    private static readonly HashSet<string> PowerShells = new(StringComparer.OrdinalIgnoreCase)
    {
        "powershell", "pwsh", "powershell_ise"
    };

    private static readonly HashSet<string> Evaluators = new(StringComparer.OrdinalIgnoreCase)
    {
        "eval", "iex", "invoke-expression", "invoke-command", "icm"
    };

    private static readonly HashSet<string> PackageRunners = new(StringComparer.OrdinalIgnoreCase)
    {
        "npx", "pnpx", "bunx"
    };

    private static readonly string[] DangerousApiFragments =
    [
        "::delete(", "::move(", "::copy(", "::writealltext(", "::writeallbytes(", "::writealllines(", ".delete()"
    ];

    private static readonly HashSet<string> NullDevices = new(StringComparer.OrdinalIgnoreCase)
    {
        "/dev/null", "/dev/stdout", "/dev/stderr", "/dev/tty", "nul", "$null", "con"
    };

    /// <summary>Null when the line does not touch existing files destructively; otherwise why it does.</summary>
    /// <param name="paths">Answers whether a path the command names exists; relative paths are passed as written. Null assumes every path exists.</param>
    public static DestructiveCommandVerdict? Classify(string? commandLine, PathProbe? paths = null)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        var findings = new DestructiveFindings();
        Walk(commandLine, paths ?? PathProbe.Unknown, findings, depth: 0);
        return findings.ToVerdict();
    }

    internal static void Walk(string commandLine, PathProbe paths, DestructiveFindings findings, int depth)
    {
        if (depth > MaxDepth)
        {
            findings.Add(DestructiveFindings.Unsure, Shorten(commandLine));
            return;
        }

        var lowered = commandLine.ToLowerInvariant();
        if (DangerousApiFragments.Any(lowered.Contains))
        {
            findings.Add(DestructiveFindings.Delete, Shorten(commandLine));
        }

        var parsed = ShellLexer.Parse(commandLine);
        if (!parsed.Succeeded)
        {
            findings.Add(DestructiveFindings.Unsure, Shorten(commandLine));
            return;
        }

        foreach (var substitution in parsed.Substitutions)
        {
            Walk(substitution, paths, findings, depth + 1);
        }

        foreach (var segment in parsed.Segments)
        {
            CheckRedirects(segment, paths, findings);
            CheckWords(segment.Words.ToList(), segment.RawText, paths, findings, depth);
        }
    }

    private static void CheckRedirects(ShellSegment segment, PathProbe paths, DestructiveFindings findings)
    {
        foreach (var redirect in segment.Redirects)
        {
            if (redirect.Append || NullDevices.Contains(redirect.Target.Text)) continue;
            if (redirect.Target.IsUncertain)
            {
                findings.Add(DestructiveFindings.Unsure, Shorten(segment.RawText));
            }
            else if (paths.Exists(redirect.Target.Text))
            {
                findings.Add(DestructiveFindings.Overwrite, $"> {redirect.Target.Text}");
            }
        }
    }

    /// <summary>Looks through wrappers to the program a segment really runs, then applies the program rules.</summary>
    internal static void CheckWords(List<ShellWord> words, string raw, PathProbe paths, DestructiveFindings findings, int depth)
    {
        bool fromStdin = false;
        while (true)
        {
            int start = 0;
            while (start < words.Count && IsAssignment(words[start])) start++;
            if (start >= words.Count) return;
            words = words.GetRange(start, words.Count - start);

            var program = ProgramName(words[0]);
            if (words[0].IsUncertain)
            {
                findings.Add(DestructiveFindings.Unsure, Shorten(raw));
                return;
            }

            if (program == "command" && words.Count > 1 && words[1].Text is "-v" or "-V") return;

            if (PassThroughWrappers.Contains(program) || program == "xargs")
            {
                fromStdin |= program == "xargs";
                words = SkipWrapperOptions(words, program);
                continue;
            }

            if (PackageRunners.Contains(program) ||
                (words.Count > 1 && ((program is "pnpm" or "yarn" && words[1].Text == "dlx") || (program == "npm" && words[1].Text is "exec" or "x"))))
            {
                words = SkipRunnerOptions(words, PackageRunners.Contains(program) ? 1 : 2);
                continue;
            }

            if (Shells.Contains(program) || program == "busybox")
            {
                InlineScripts.ShellScript(words, raw, paths, findings, depth);
                return;
            }

            if (PowerShells.Contains(program))
            {
                InlineScripts.PowerShellScript(words, raw, paths, findings, depth);
                return;
            }

            if (program == "cmd")
            {
                InlineScripts.CmdScript(words, paths, findings, depth);
                return;
            }

            if (Evaluators.Contains(program))
            {
                Walk(Join(words, 1), paths, findings, depth + 1);
                return;
            }

            DestructiveProgramRules.Apply(program, words, raw, paths, findings, fromStdin, depth);
            return;
        }
    }

    internal static string ProgramName(ShellWord word)
    {
        var text = word.Text.TrimStart('\\');
        int slash = Math.Max(text.LastIndexOf('/'), text.LastIndexOf('\\'));
        if (slash >= 0) text = text[(slash + 1)..];
        text = text.ToLowerInvariant();
        return text.EndsWith(".exe", StringComparison.Ordinal) ? text[..^4] : text;
    }

    internal static string Join(List<ShellWord> words, int from) =>
        string.Join(' ', words.Skip(from).Select(w => w.Text));

    internal static string Shorten(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= 200 ? trimmed : trimmed[..200] + " …";
    }

    private static bool IsAssignment(ShellWord word)
    {
        int eq = word.Text.IndexOf('=');
        if (eq <= 0) return false;
        var name = word.Text[..eq];
        return (char.IsLetter(name[0]) || name[0] == '_') && name.All(c => char.IsLetterOrDigit(c) || c == '_');
    }

    /// <summary>Drops a wrapper and its own options (and the values of the few options that take one).</summary>
    private static List<ShellWord> SkipWrapperOptions(List<ShellWord> words, string program)
    {
        int i = 1;
        while (i < words.Count)
        {
            var t = words[i].Text;
            if (t == "--") { i++; break; }
            if (IsAssignment(words[i]) && program == "env") { i++; continue; }
            if (program is "timeout" && !t.StartsWith('-') && i == 1) { i++; break; }
            if (!t.StartsWith('-') && !(t.StartsWith('/') && program is "start" && t.Length <= 4)) break;
            bool takesValue = (program, t) switch
            {
                ("sudo", "-u" or "-g" or "-C" or "-D" or "-h" or "-p" or "-r" or "-t" or "-U") => true,
                ("nice", "-n") or ("ionice", "-c" or "-n") => true,
                ("env", "-u" or "-C" or "-S") => true,
                ("xargs", "-n" or "-I" or "-L" or "-P" or "-s" or "-d" or "-E" or "-a") => true,
                ("timeout", "-s" or "-k" or "--signal" or "--kill-after") => true,
                ("watch", "-n" or "-d") => true,
                _ => false
            };
            i += takesValue ? 2 : 1;
            if (program == "timeout" && i < words.Count && !words[i].Text.StartsWith('-')) { i++; break; }
        }
        return words.GetRange(Math.Min(i, words.Count), words.Count - Math.Min(i, words.Count));
    }

    private static List<ShellWord> SkipRunnerOptions(List<ShellWord> words, int skip)
    {
        int i = skip;
        while (i < words.Count)
        {
            var t = words[i].Text;
            if (t == "--") { i++; break; }
            if (!t.StartsWith('-')) break;
            i += t is "-p" or "--package" or "-c" or "--call" ? 2 : 1;
        }
        return words.GetRange(Math.Min(i, words.Count), words.Count - Math.Min(i, words.Count));
    }
}
