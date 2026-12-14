namespace EsCode.Application.Services.Guards;

/// <summary>
/// RECOGNISES terminal commands that delete, move or overwrite files or change database data (issue #52), for POSIX
/// shells, PowerShell and cmd: every simple command of the line (<c>&amp;&amp;</c>, <c>;</c>, <c>|</c> chains, subshells,
/// command substitutions, scripts handed to <c>sh -c</c>, <c>bash -c</c>, <c>powershell -Command</c>, <c>cmd /c</c>,
/// <c>eval</c>, here-documents fed to a shell …) is looked at. It only works in the deny direction: what it finds makes a
/// command stricter, and finding nothing never makes a command safe — that is decided by <see cref="StrictSafeCommands"/>
/// alone (see <see cref="CommandGuard"/>). Things it cannot see into are reported as <c>terminal-unsure</c> with the
/// reason, shown in the approval.
/// </summary>
public static class DestructiveCommandClassifier
{
    private const int MaxDepth = 6;

    private static readonly string[] DangerousApiFragments =
    [
        "::delete(", "::move(", "::copy(", "::writealltext(", "::writeallbytes(", "::writealllines(", ".delete()"
    ];

    private static readonly HashSet<string> NullDevices = new(StringComparer.OrdinalIgnoreCase)
    {
        "/dev/null", "/dev/stdout", "/dev/stderr", "/dev/tty", "nul", "$null", "con"
    };

    /// <summary>Shell keywords and grouping words that only precede the real command.</summary>
    private static readonly HashSet<string> LeadingKeywords = new(StringComparer.Ordinal)
    {
        "{", "}", "!", "if", "then", "else", "elif", "fi", "while", "until", "do", "done", "time", "coproc"
    };

    /// <summary>Keywords that bind variables or define code; what follows cannot be judged word by word.</summary>
    private static readonly HashSet<string> OpaqueKeywords = new(StringComparer.Ordinal)
    {
        "for", "case", "esac", "select", "function", "in"
    };

    /// <summary>Null when the line is understood and not destructive; otherwise why it is (or may be).</summary>
    /// <param name="paths">Answers whether a path the command names exists; relative paths are passed as written. Null assumes every path exists.</param>
    /// <param name="dialect">The shell that will run the line; <see cref="ShellDialect.Unknown"/> is the conservative default.</param>
    public static DestructiveCommandVerdict? Classify(string? commandLine, PathProbe? paths = null, ShellDialect dialect = ShellDialect.Unknown)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        var findings = new DestructiveFindings();
        Walk(commandLine, new WalkState(paths ?? PathProbe.Unknown, findings, dialect, 0));
        return findings.ToVerdict();
    }

    internal static void Walk(string commandLine, WalkState state)
    {
        if (state.Depth > MaxDepth)
        {
            state.Unsure("Komut çok derin iç içe", commandLine);
            return;
        }

        var lowered = commandLine.ToLowerInvariant();
        if (DangerousApiFragments.Any(lowered.Contains))
        {
            state.Findings.Add(DestructiveFindings.Delete, Shorten(commandLine));
        }
        if (lowered.Contains("setenvironmentvariable", StringComparison.Ordinal) || lowered.Contains("$env:", StringComparison.Ordinal))
        {
            state.Unsure("Ortam değişkeni ayarlanıyor; sonraki komutların ne çalıştıracağını değiştirebilir", commandLine);
        }

        var parsed = ShellLexer.Parse(commandLine, state.Dialect);
        if (!parsed.Succeeded)
        {
            state.Unsure("Tırnak veya parantez dengesiz; komut çözümlenemedi", commandLine);
            return;
        }

        foreach (var substitution in parsed.Substitutions)
        {
            Walk(substitution, state.Nested());
        }

        foreach (var segment in parsed.Segments)
        {
            CheckRedirects(segment, state);
            CheckWords(segment.Words.ToList(), segment.RawText, state with { Segment = segment });
        }
    }

    private static void CheckRedirects(ShellSegment segment, WalkState state)
    {
        foreach (var redirect in segment.Redirects)
        {
            if (redirect.Append || NullDevices.Contains(redirect.Target.Text)) continue;
            if (redirect.Target.IsUncertain)
            {
                state.Unsure("Yönlendirme hedefi çalışma anında belirleniyor", segment.RawText);
            }
            else if (state.Exists(redirect.Target))
            {
                state.Findings.Add(DestructiveFindings.Overwrite, $"> {redirect.Target.Text}");
            }
        }
    }

    /// <summary>Looks through keywords and wrappers to the program a segment really runs, then judges it.</summary>
    internal static void CheckWords(List<ShellWord> words, string raw, WalkState state)
    {
        while (true)
        {
            int start = 0;
            while (start < words.Count && (LeadingKeywords.Contains(words[start].Text) || CommandWrappers.IsAssignment(words[start])))
            {
                if (CommandWrappers.IsAssignment(words[start]))
                {
                    // An environment variable can change what the command runs (PAGER, LESSOPEN, NODE_OPTIONS, PSQLRC …).
                    state.Unsure($"'{words[start].Text.Split('=')[0]}' ortam değişkeni ayarlanıyor; komutun ne çalıştıracağını değiştirebilir", raw);
                }
                start++;
            }
            if (start >= words.Count) return;
            words = words.GetRange(start, words.Count - start);

            var first = words[0];
            if (first.IsUncertain)
            {
                state.Unsure("Program adı çalışma anında belirleniyor (değişken veya komut yerine koyma)", raw);
                return;
            }
            if (OpaqueKeywords.Contains(first.Text))
            {
                state.Unsure($"'{first.Text}' yapısı satır satır değerlendirilemiyor", raw);
                return;
            }

            var program = ProgramName(first);
            if (program == "xargs") state = state with { FromStdin = true };
            if (CommandWrappers.TryUnwrap(program, words, raw, state, out var inner))
            {
                if (inner is null) return; // the wrapper handled (or reported) everything itself
                words = inner;
                continue;
            }

            Judge(program, words, raw, state);
            return;
        }
    }

    private static void Judge(string program, List<ShellWord> words, string raw, WalkState state)
    {
        if (DestructiveProgramRules.TryApply(program, words, raw, state)) return;
        if (DatabaseRules.TryApply(program, words, raw, state)) return;
        if (MigrationRules.TryApply(program, words, raw, state)) return;
        if (InterpreterRules.TryApply(program, words, raw, state)) return;
        PackageScriptRules.TryApply(program, words, raw, state);
    }

    internal static string ProgramName(ShellWord word)
    {
        var text = word.Text;
        int slash = Math.Max(text.LastIndexOf('/'), text.LastIndexOf('\\'));
        if (slash >= 0) text = text[(slash + 1)..];
        text = text.ToLowerInvariant();
        foreach (var extension in new[] { ".exe", ".cmd", ".bat", ".com" })
        {
            if (text.EndsWith(extension, StringComparison.Ordinal)) return text[..^extension.Length];
        }
        return text;
    }

    /// <summary>Re-joins words with spaces, as <c>eval</c>, <c>cmd /c</c> and <c>-Command</c> do before re-reading them.</summary>
    internal static string Join(IEnumerable<ShellWord> words) => string.Join(' ', words.Select(w => w.Text));

    internal static string Shorten(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= 200 ? trimmed : trimmed[..200] + " …";
    }
}
