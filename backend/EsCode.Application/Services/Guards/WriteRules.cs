namespace EsCode.Application.Services.Guards;

/// <summary>
/// Programs that write a file they are given: <c>tee</c> (unless <c>-a</c>), <c>Tee-Object</c>, <c>Set-Content</c> and
/// <c>Out-File</c> (unless <c>-Append</c>), <c>New-Item -Force</c> and <c>dd of=…</c>. Destructive when the file already
/// exists or cannot be known.
/// </summary>
internal static class WriteRules
{
    private static readonly HashSet<string> PathParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        "-path", "-literalpath", "-lp", "-filepath", "-pspath", "-name"
    };

    private static readonly HashSet<string> Switches = new(StringComparer.OrdinalIgnoreCase)
    {
        "-force", "-nonewline", "-noclobber", "-passthru", "-whatif", "-confirm", "-asbytestream"
    };

    public static void Check(string program, List<ShellWord> args, string detail, PathProbe paths, DestructiveFindings findings, bool fromStdin)
    {
        var targets = new List<ShellWord>();
        switch (program)
        {
            case "tee":
                if (args.Any(a => a.Text is "-a" or "--append")) return;
                targets.AddRange(args.Where(a => !a.Text.StartsWith('-')));
                break;
            case "dd":
                targets.AddRange(args.Where(a => a.Text.StartsWith("of=", StringComparison.Ordinal)).Select(a => a with { Text = a.Text[3..] }));
                break;
            case "new-item" or "ni":
                if (!args.Any(a => a.Text.Length >= 3 && "-force".StartsWith(a.Text, StringComparison.OrdinalIgnoreCase))) return;
                targets.AddRange(PowerShellTargets(args));
                break;
            default:
                if (args.Any(a => a.Text.Length >= 3 && "-append".StartsWith(a.Text, StringComparison.OrdinalIgnoreCase))) return;
                targets.AddRange(PowerShellTargets(args));
                if (program == "set-content" && targets.Count == 0) findings.Add(DestructiveFindings.Unsure, detail);
                break;
        }

        foreach (var target in targets)
        {
            if (fromStdin || target.IsUncertain)
            {
                findings.Add(DestructiveFindings.Unsure, detail, recursive: target.HasGlob);
                return;
            }
            if (paths.Exists(target.Text))
            {
                findings.Add(DestructiveFindings.Overwrite, detail);
                return;
            }
        }
    }

    /// <summary>The value of <c>-Path</c>/<c>-FilePath</c>/<c>-LiteralPath</c>, else the first positional argument.</summary>
    private static List<ShellWord> PowerShellTargets(List<ShellWord> args)
    {
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (PathParameters.Contains(args[i].Text)) return [args[i + 1]];
        }

        for (int i = 0; i < args.Count; i++)
        {
            if (!args[i].Text.StartsWith('-')) return [args[i]];
            if (!Switches.Contains(args[i].Text)) i++; // a named parameter and its value
        }
        return [];
    }
}
