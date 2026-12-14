namespace EsCode.Application.Services.Guards;

/// <summary>
/// The wrappers <see cref="DestructiveCommandClassifier"/> looks through: programs that run another command
/// (<c>sudo</c>, <c>env</c> incl. <c>-S</c>, <c>xargs</c>, <c>timeout</c>, <c>nohup</c>, <c>npx</c> …), shells given a
/// script (<c>sh -c</c>, <c>powershell -Command</c>, <c>cmd /c</c>), evaluators (<c>eval</c>, <c>Invoke-Expression</c>)
/// and PowerShell script blocks (<c>&amp; { … }</c>, <c>% { … }</c>, <c>ForEach-Object { … }</c>). Anything a wrapper
/// would run that is not visible here (a sourced file, stdin) is reported as unsure.
/// </summary>
internal static class CommandWrappers
{
    private static readonly HashSet<string> PassThrough = new(StringComparer.OrdinalIgnoreCase)
    {
        "sudo", "doas", "nohup", "time", "nice", "ionice", "stdbuf", "builtin", "exec", "timeout",
        "chronic", "caffeinate", "call", "start", "start-process", "saps", "command", "watch", "unbuffer", "xargs"
    };

    private static readonly HashSet<string> ScriptBlockTakers = new(StringComparer.OrdinalIgnoreCase)
    {
        "%", "foreach-object", "foreach", "where-object", "where", "?", "invoke-command", "icm", "start-job", "&", "."
    };

    private static readonly HashSet<string> Evaluators = new(StringComparer.OrdinalIgnoreCase)
    {
        "eval", "iex", "invoke-expression"
    };

    /// <summary>Environment variables whose value a program runs as code or loads as a library.</summary>
    private static readonly HashSet<string> DangerousVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "GIT_SSH_COMMAND", "GIT_SSH", "GIT_EDITOR", "GIT_PAGER", "GIT_EXTERNAL_DIFF", "GIT_ASKPASS", "GIT_EXEC_PATH",
        "PAGER", "EDITOR", "VISUAL", "LD_PRELOAD", "LD_LIBRARY_PATH", "DYLD_INSERT_LIBRARIES", "DYLD_LIBRARY_PATH",
        "BASH_ENV", "ENV", "NODE_OPTIONS", "PYTHONSTARTUP", "PYTHONPATH", "PROMPT_COMMAND", "SHELLOPTS", "PS4",
        "IFS", "PATH", "npm_config_script_shell"
    };

    public static bool IsAssignment(ShellWord word)
    {
        int eq = word.Text.IndexOf('=');
        if (eq <= 0) return false;
        var name = word.Text[..eq];
        return (char.IsLetter(name[0]) || name[0] == '_') && name.All(c => char.IsLetterOrDigit(c) || c == '_');
    }

    public static bool IsDangerousAssignment(ShellWord word)
    {
        if (!IsAssignment(word)) return false;
        var name = word.Text[..word.Text.IndexOf('=')];
        return DangerousVariables.Contains(name) || name.StartsWith("GIT_CONFIG", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when <paramref name="program"/> is a wrapper. <paramref name="inner"/> is then the command it runs, or
    /// null when the wrapper was judged here completely (a script walked, or reported unsure).
    /// </summary>
    public static bool TryUnwrap(string program, List<ShellWord> words, string raw, WalkState state, out List<ShellWord>? inner)
    {
        inner = null;
        if (program == "command" && words.Count > 1 && words[1].Text is "-v" or "-V") return true;

        if (program == "env")
        {
            return UnwrapEnv(words, raw, state, out inner);
        }
        if (program is "export" or "set" or "setx" or "declare" or "typeset" or "local" or "readonly")
        {
            if (words.Skip(1).Any(IsDangerousAssignment)) state.Unsure("Komut çalıştırabilen bir ortam değişkeni ayarlanıyor", raw);
            return true;
        }
        if (PassThrough.Contains(program))
        {
            inner = SkipOptions(words, program);
            return true;
        }
        if (program is "npx" or "pnpx" or "bunx" ||
            (words.Count > 1 && ((program is "pnpm" or "yarn" && words[1].Text == "dlx") || (program == "npm" && words[1].Text is "exec" or "x"))))
        {
            inner = SkipRunnerOptions(words, program is "npx" or "pnpx" or "bunx" ? 1 : 2);
            return true;
        }
        if (ScriptBlockTakers.Contains(program) && words.Skip(1).Any(w => w.Text.StartsWith('{')))
        {
            var block = DestructiveCommandClassifier.Join(words.Skip(1)).Trim();
            DestructiveCommandClassifier.Walk(block.Trim('{', '}', ' '), state.Nested(ShellDialect.PowerShell));
            return true;
        }
        if (program is "source" or ".")
        {
            state.Unsure("Bir betik dosyası çalıştırılıyor; içeriği görülemiyor", raw);
            return true;
        }
        if (Evaluators.Contains(program))
        {
            if (words.Count == 1)
            {
                state.Unsure("Değerlendirilecek kod standart girdiden geliyor", raw);
                return true;
            }
            DestructiveCommandClassifier.Walk(DestructiveCommandClassifier.Join(words.Skip(1)), state.Nested());
            return true;
        }
        if (InlineScripts.TryApply(program, words, raw, state)) return true;
        return false;
    }

    /// <summary><c>env [-i] [-u NAME] [-C DIR] [NAME=value]… [-S "cmd args"] [--] cmd args</c>.</summary>
    private static bool UnwrapEnv(List<ShellWord> words, string raw, WalkState state, out List<ShellWord>? inner)
    {
        inner = null;
        int i = 1;
        while (i < words.Count)
        {
            var t = words[i].Text;
            if (t == "--") { i++; break; }
            if (IsAssignment(words[i]))
            {
                if (IsDangerousAssignment(words[i]))
                {
                    state.Unsure($"'{t.Split('=')[0]}' ortam değişkeni komut çalıştırabilir", raw);
                    return true;
                }
                i++;
                continue;
            }
            if (t is "-S" or "--split-string" || t.StartsWith("-S", StringComparison.Ordinal) || t.StartsWith("--split-string=", StringComparison.Ordinal))
            {
                string split = t is "-S" or "--split-string"
                    ? (i + 1 < words.Count ? words[++i].Text : string.Empty)
                    : t.StartsWith("--", StringComparison.Ordinal) ? t["--split-string=".Length..] : t[2..];
                var rest = DestructiveCommandClassifier.Join(words.Skip(i + 1));
                DestructiveCommandClassifier.Walk((split + " " + rest).Trim(), state.Nested(ShellDialect.Posix));
                return true;
            }
            if (!t.StartsWith('-')) break;
            i += t is "-u" or "--unset" or "-C" or "--chdir" or "-P" ? 2 : 1;
        }
        inner = words.GetRange(Math.Min(i, words.Count), words.Count - Math.Min(i, words.Count));
        return true;
    }

    private static List<ShellWord> SkipOptions(List<ShellWord> words, string program)
    {
        int i = 1;
        bool durationPending = program == "timeout";
        while (i < words.Count)
        {
            var t = words[i].Text;
            if (t == "--") { i++; break; }
            if (!t.StartsWith('-') && !(t.StartsWith('/') && program is "start" && t.Length <= 4))
            {
                if (durationPending) { durationPending = false; i++; continue; }
                break;
            }
            bool takesValue = (program, t) switch
            {
                ("sudo", "-u" or "-g" or "-C" or "-D" or "-h" or "-p" or "-r" or "-t" or "-U") => true,
                ("doas", "-u" or "-C") => true,
                ("nice", "-n") or ("ionice", "-c" or "-n") => true,
                ("xargs", "-n" or "-I" or "-L" or "-P" or "-s" or "-d" or "-E" or "-a") => true,
                ("timeout", "-s" or "-k" or "--signal" or "--kill-after") => true,
                ("watch", "-n" or "-d") => true,
                ("start-process" or "saps", "-workingdirectory" or "-verb" or "-windowstyle") => true,
                _ => false
            };
            i += takesValue ? 2 : 1;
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
