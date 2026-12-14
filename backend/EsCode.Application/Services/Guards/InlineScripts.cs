namespace EsCode.Application.Services.Guards;

/// <summary>
/// Shell wrappers of <see cref="DestructiveCommandClassifier"/>: finds the script a shell is asked to run
/// (<c>bash -c "…"</c>, <c>powershell -Command …</c>, <c>cmd /c …</c>) and classifies it like a command line of its own.
/// A shell that reads its script from stdin counts as unsure; one that runs a script file is a known gap.
/// </summary>
internal static class InlineScripts
{
    private static readonly HashSet<string> PowerShellValueOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "-executionpolicy", "-ep", "-ex", "-windowstyle", "-w", "-workingdirectory", "-wd", "-configurationname",
        "-outputformat", "-of", "-inputformat", "-if", "-version", "-v", "-psconsolefile", "-settingsfile"
    };

    public static void ShellScript(List<ShellWord> words, string raw, PathProbe paths, DestructiveFindings findings, int depth)
    {
        int i = 1;
        if (DestructiveCommandClassifier.ProgramName(words[0]) == "busybox")
        {
            // "busybox rm -rf x" runs the applet named by the next word.
            if (words.Count > 1 && !DestructiveCommandClassifier.ProgramName(words[1]).EndsWith("sh", StringComparison.Ordinal))
            {
                DestructiveCommandClassifier.CheckWords(words.GetRange(1, words.Count - 1), raw, paths, findings, depth);
                return;
            }
            i = 2;
        }

        for (; i < words.Count; i++)
        {
            var t = words[i].Text;
            if (t.StartsWith("--", StringComparison.Ordinal)) continue;
            if (t.StartsWith('-') || t.StartsWith('+'))
            {
                if (t.Contains('c') && i + 1 < words.Count)
                {
                    DestructiveCommandClassifier.Walk(words[i + 1].Text, paths, findings, depth + 1);
                    return;
                }
                if (t.Contains('c')) break;
                continue;
            }

            // A script file: what it does is not visible here (known gap).
            return;
        }

        // No script on the command line: the shell runs whatever arrives on stdin ("curl … | sh").
        findings.Add(DestructiveFindings.Unsure, DestructiveCommandClassifier.Shorten(raw));
    }

    public static void PowerShellScript(List<ShellWord> words, string raw, PathProbe paths, DestructiveFindings findings, int depth)
    {
        for (int i = 1; i < words.Count; i++)
        {
            var t = words[i].Text;
            var lower = t.ToLowerInvariant();
            if (lower.StartsWith('-') || lower.StartsWith('/'))
            {
                var name = "-" + lower.TrimStart('-', '/');
                if (name.Length >= 2 && "-command".StartsWith(name, StringComparison.Ordinal))
                {
                    DestructiveCommandClassifier.Walk(DestructiveCommandClassifier.Join(words, i + 1), paths, findings, depth + 1);
                    return;
                }
                if (name.Length >= 2 && ("-encodedcommand".StartsWith(name, StringComparison.Ordinal) || name == "-e" || name == "-ec"))
                {
                    findings.Add(DestructiveFindings.Unsure, DestructiveCommandClassifier.Shorten(raw));
                    return;
                }
                if (name.Length >= 2 && "-file".StartsWith(name, StringComparison.Ordinal))
                {
                    return; // A script file (known gap).
                }
                if (PowerShellValueOptions.Contains(name)) i++;
                continue;
            }

            // The first plain word starts the command text (Windows PowerShell) or names a script file (pwsh);
            // classifying it as a command covers both conservatively.
            DestructiveCommandClassifier.Walk(DestructiveCommandClassifier.Join(words, i), paths, findings, depth + 1);
            return;
        }

        findings.Add(DestructiveFindings.Unsure, DestructiveCommandClassifier.Shorten(raw));
    }

    public static void CmdScript(List<ShellWord> words, PathProbe paths, DestructiveFindings findings, int depth)
    {
        for (int i = 1; i < words.Count; i++)
        {
            var t = words[i].Text.ToLowerInvariant();
            if (t is "/c" or "/k" or "/r")
            {
                DestructiveCommandClassifier.Walk(DestructiveCommandClassifier.Join(words, i + 1), paths, findings, depth + 1);
                return;
            }
            if (t.StartsWith('/')) continue;
            DestructiveCommandClassifier.Walk(DestructiveCommandClassifier.Join(words, i), paths, findings, depth + 1);
            return;
        }
    }
}
