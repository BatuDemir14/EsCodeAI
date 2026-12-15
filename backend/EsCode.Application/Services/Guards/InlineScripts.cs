using System.Text;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// Shells given a script on the command line: <c>sh/bash/zsh/dash … -c "…"</c>, <c>powershell/pwsh -Command …</c>
/// (and <c>-EncodedCommand</c>, decoded) and <c>cmd /c …</c>. The script is classified like a command line of its own,
/// in that shell's dialect. Option values are skipped (<c>-o x</c>, <c>-O x</c>, <c>+o x</c>, <c>-ExecutionPolicy x</c> …).
/// A shell that runs a script file (<c>bash x.sh</c>, <c>pwsh -File x.ps1</c>), an rc/init file, or reads its script
/// from stdin (<c>curl … | sh</c>, here-documents) is unsure: what it runs is not visible here.
/// </summary>
internal static class InlineScripts
{
    private static readonly HashSet<string> Shells = new(StringComparer.OrdinalIgnoreCase)
    {
        "sh", "bash", "zsh", "dash", "ksh", "mksh", "ash", "fish", "csh", "tcsh", "busybox"
    };

    private static readonly HashSet<string> PowerShells = new(StringComparer.OrdinalIgnoreCase)
    {
        "powershell", "pwsh", "powershell_ise"
    };

    private static readonly HashSet<string> PowerShellValueOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "-executionpolicy", "-ep", "-ex", "-exec", "-windowstyle", "-w", "-workingdirectory", "-wd", "-configurationname",
        "-outputformat", "-of", "-o", "-inputformat", "-if", "-i", "-version", "-v", "-psconsolefile", "-settingsfile",
        "-custompipename", "-configurationfile"
    };

    public static bool TryApply(string program, List<ShellWord> words, string raw, WalkState state)
    {
        if (Shells.Contains(program))
        {
            ShellScript(program, words, raw, state);
            return true;
        }
        if (PowerShells.Contains(program))
        {
            PowerShellScript(words, raw, state);
            return true;
        }
        if (program == "cmd")
        {
            CmdScript(words, raw, state);
            return true;
        }
        return false;
    }

    private static void ShellScript(string program, List<ShellWord> words, string raw, WalkState state)
    {
        int i = 1;
        if (program == "busybox")
        {
            if (words.Count < 2) return;
            if (!DestructiveCommandClassifier.ProgramName(words[1]).EndsWith("sh", StringComparison.Ordinal))
            {
                DestructiveCommandClassifier.CheckWords(words.GetRange(1, words.Count - 1), raw, state);
                return;
            }
            i = 2;
        }

        for (; i < words.Count; i++)
        {
            var t = words[i].Text;
            if (t is "--rcfile" or "--init-file" || t.StartsWith("--rcfile=", StringComparison.Ordinal) || t.StartsWith("--init-file=", StringComparison.Ordinal))
            {
                state.Unsure("Kabuk bir başlangıç dosyası yüklüyor; içeriği görülemiyor", raw);
                return;
            }
            if (t is "-o" or "+o" or "-O" or "+O") { i++; continue; }
            if (t.StartsWith("--", StringComparison.Ordinal)) continue;
            if (t.Length > 1 && (t[0] == '-' || t[0] == '+'))
            {
                if (t[0] == '-' && t.Contains('c'))
                {
                    if (i + 1 >= words.Count) break;
                    DestructiveCommandClassifier.Walk(words[i + 1].Text, state.Nested(ShellDialect.Posix));
                    return;
                }
                if (t.Contains('s')) break; // -s: the script comes from stdin (judged below)
                continue;
            }

            state.Unsure("Kabuk bir betik dosyası çalıştırıyor; içeriği görülemiyor", raw);
            return;
        }

        WalkStdin(raw, state, ShellDialect.Posix, "Kabuk");
    }

    /// <summary>A shell reading its script from stdin: judged when the script is visible (here-document, echo, a readable file).</summary>
    private static void WalkStdin(string raw, WalkState state, ShellDialect dialect, string shell)
    {
        var input = StdinSource.Resolve(state);
        if (input.Visible && input.Text is not null) DestructiveCommandClassifier.Walk(input.Text, state.Nested(dialect));
        else state.Unsure($"{shell} komutlarını standart girdiden okuyor; içerikleri görülemiyor", raw);
    }

    private static void PowerShellScript(List<ShellWord> words, string raw, WalkState state)
    {
        for (int i = 1; i < words.Count; i++)
        {
            var lower = words[i].Text.ToLowerInvariant();
            if (lower.StartsWith('-') || lower.StartsWith('/'))
            {
                var name = "-" + lower.TrimStart('-', '/');
                if (name.Length >= 2 && "-command".StartsWith(name, StringComparison.Ordinal))
                {
                    DestructiveCommandClassifier.Walk(DestructiveCommandClassifier.Join(words.Skip(i + 1)), state.Nested(ShellDialect.PowerShell));
                    return;
                }
                if (name.Length >= 2 && "-encodedcommand".StartsWith(name, StringComparison.Ordinal))
                {
                    if (i + 1 < words.Count && TryDecode(words[i + 1].Text) is { } decoded)
                    {
                        DestructiveCommandClassifier.Walk(decoded, state.Nested(ShellDialect.PowerShell));
                    }
                    else
                    {
                        state.Unsure("-EncodedCommand çözülemedi", raw);
                    }
                    return;
                }
                if (name.Length >= 2 && "-file".StartsWith(name, StringComparison.Ordinal))
                {
                    state.Unsure("PowerShell bir betik dosyası çalıştırıyor; içeriği görülemiyor", raw);
                    return;
                }
                if (PowerShellValueOptions.Contains(name)) i++;
                continue;
            }

            // Windows PowerShell reads the rest as a command, pwsh as a script file; a script path is an unknown program, so it stays unsure.
            DestructiveCommandClassifier.Walk(DestructiveCommandClassifier.Join(words.Skip(i)), state.Nested(ShellDialect.PowerShell));
            return;
        }

        WalkStdin(raw, state, ShellDialect.PowerShell, "PowerShell");
    }

    private static void CmdScript(List<ShellWord> words, string raw, WalkState state)
    {
        for (int i = 1; i < words.Count; i++)
        {
            var t = words[i].Text.ToLowerInvariant();
            if (t is "/c" or "/k" or "/r")
            {
                DestructiveCommandClassifier.Walk(DestructiveCommandClassifier.Join(words.Skip(i + 1)), state.Nested(ShellDialect.Cmd));
                return;
            }
            if (t.StartsWith('/')) continue;
            DestructiveCommandClassifier.Walk(DestructiveCommandClassifier.Join(words.Skip(i)), state.Nested(ShellDialect.Cmd));
            return;
        }

        WalkStdin(raw, state, ShellDialect.Cmd, "cmd");
    }

    /// <summary>PowerShell's <c>-EncodedCommand</c>: base64 of UTF-16LE text.</summary>
    private static string? TryDecode(string base64)
    {
        try
        {
            var text = Encoding.Unicode.GetString(Convert.FromBase64String(base64));
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
