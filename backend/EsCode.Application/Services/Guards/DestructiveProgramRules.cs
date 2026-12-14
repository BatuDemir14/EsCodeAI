namespace EsCode.Application.Services.Guards;

/// <summary>
/// The programs <see cref="DestructiveCommandClassifier"/> models in full: deleters (always destructive), truncators,
/// movers/copiers and file writers (destructive onto existing targets), <c>git</c>, <c>find</c>, <c>sed -i</c> and
/// <c>dotnet clean</c>. Each rule either reports what it found or decides the command is harmless.
/// </summary>
internal static class DestructiveProgramRules
{
    private static readonly HashSet<string> Deleters = new(StringComparer.OrdinalIgnoreCase)
    {
        "rm", "rmdir", "unlink", "shred", "srm", "wipe", "rimraf", "del-cli", "trash", "trash-put", "trash-empty",
        "remove-item", "ri", "del", "erase", "rd", "remove-itemproperty", "rimraf.cmd"
    };

    private static readonly HashSet<string> Truncators = new(StringComparer.OrdinalIgnoreCase)
    {
        "truncate", "clear-content", "clc", "clear-item"
    };

    private static readonly HashSet<string> MoversAndCopiers = new(StringComparer.OrdinalIgnoreCase)
    {
        "mv", "move", "move-item", "mi", "cp", "copy", "copy-item", "cpi", "xcopy", "robocopy", "rsync", "ren", "rename", "rename-item", "rni"
    };

    private static readonly HashSet<string> Writers = new(StringComparer.OrdinalIgnoreCase)
    {
        "tee", "tee-object", "set-content", "out-file", "new-item", "ni", "dd"
    };

    /// <summary>True when the program is modelled here; its findings (if any) are recorded in <paramref name="state"/>.</summary>
    public static bool TryApply(string program, List<ShellWord> words, string raw, WalkState state)
    {
        var detail = DestructiveCommandClassifier.Shorten(raw);
        var args = words.Skip(1).ToList();
        var findings = state.Findings;

        if (Deleters.Contains(program) || (program == "gio" && args.Count > 0 && args[0].Text is "trash" or "remove"))
        {
            findings.Add(DestructiveFindings.Delete, detail, IsRecursiveDelete(args) || args.Any(a => a.HasGlob) || state.FromStdin);
            return true;
        }
        if (Truncators.Contains(program))
        {
            findings.Add(DestructiveFindings.Overwrite, detail, args.Any(a => a.HasGlob));
            return true;
        }
        if (MoversAndCopiers.Contains(program))
        {
            MoveRules.Check(program, args, detail, state);
            return true;
        }
        if (Writers.Contains(program))
        {
            WriteRules.Check(program, args, detail, state);
            return true;
        }

        switch (program)
        {
            case "git":
                GitRules.Check(args, raw, state);
                return true;
            case "find":
                CheckFind(args, raw, state);
                return true;
            case "sed" or "gsed" when args.Any(a => a.Text.StartsWith("-i", StringComparison.Ordinal) || a.Text.StartsWith("--in-place", StringComparison.Ordinal) || (a.Text.StartsWith('-') && !a.Text.StartsWith("--", StringComparison.Ordinal) && a.Text.Contains('i'))):
                findings.Add(DestructiveFindings.Overwrite, detail, args.Any(a => a.HasGlob));
                return true;
            case "dotnet" when args.Count > 0 && args[0].Text.Equals("clean", StringComparison.OrdinalIgnoreCase):
                findings.Add(DestructiveFindings.Delete, detail, recursive: true);
                return true;
        }
        return false;
    }

    /// <summary><c>-r</c>, <c>-R</c>, <c>-rf</c>, <c>--recursive</c>, <c>-Recurse</c> (PowerShell), <c>/s</c> (cmd), <c>rmdir -p</c>.</summary>
    private static bool IsRecursiveDelete(List<ShellWord> args) =>
        args.Any(a =>
        {
            var t = a.Text;
            if (t.Equals("--recursive", StringComparison.OrdinalIgnoreCase)) return true;
            if (t.Length >= 3 && "-recurse".StartsWith(t, StringComparison.OrdinalIgnoreCase)) return true;
            if (t.Equals("/s", StringComparison.OrdinalIgnoreCase)) return true;
            // A short-option cluster such as -r, -rf, -Rf (not -Force).
            return t.Length is > 1 and <= 4 && t[0] == '-' && t.Skip(1).All(char.IsAsciiLetter) && (t.Contains('r') || t.Contains('R') || t == "-p");
        });

    private static void CheckFind(List<ShellWord> args, string raw, WalkState state)
    {
        for (int i = 0; i < args.Count; i++)
        {
            var t = args[i].Text;
            if (t == "-delete")
            {
                state.Findings.Add(DestructiveFindings.Delete, DestructiveCommandClassifier.Shorten(raw), recursive: true);
                continue;
            }
            if (t is "-fprint" or "-fprint0" or "-fprintf" or "-fls")
            {
                state.Unsure("find çıktıyı bir dosyaya yazıyor", raw);
                continue;
            }
            if (t is "-exec" or "-execdir" or "-ok" or "-okdir")
            {
                int end = i + 1;
                while (end < args.Count && args[end].Text is not (";" or "+")) end++;
                var inner = args.GetRange(i + 1, end - i - 1)
                    .Select(w => w.Text.Contains("{}", StringComparison.Ordinal) ? w with { HasGlob = true } : w)
                    .ToList();
                var nested = new DestructiveFindings();
                if (inner.Count > 0) DestructiveCommandClassifier.CheckWords(inner, raw, state.Nested() with { Findings = nested });
                foreach (var hit in nested.Hits)
                {
                    foreach (var d in hit.Details) state.Findings.Add(hit.Rule, d, recursive: hit.Rule != DestructiveFindings.Unsure);
                }
                i = end;
            }
        }
    }
}
