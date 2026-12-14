namespace EsCode.Application.Services.Guards;

/// <summary>
/// <c>mv</c>/<c>cp</c> and their PowerShell and cmd counterparts: destructive when the destination (or, for a folder
/// destination, the file a source would land on) already exists, or when it cannot be known. <c>robocopy /MIR</c>,
/// <c>robocopy /PURGE</c> and <c>rsync --delete</c> delete outright. <c>-n</c>/<c>--no-clobber</c> never overwrites.
/// </summary>
internal static class MoveRules
{
    private static readonly HashSet<string> CmdStylePrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "move", "copy", "xcopy", "robocopy", "ren", "rename"
    };

    private static readonly HashSet<string> PowerShellPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "move-item", "mi", "copy-item", "cpi", "rename-item", "rni"
    };

    public static void Check(string program, List<ShellWord> args, string detail, WalkState state)
    {
        var findings = state.Findings;
        if (program == "robocopy" && args.Any(a => a.Text.Equals("/mir", StringComparison.OrdinalIgnoreCase) || a.Text.Equals("/purge", StringComparison.OrdinalIgnoreCase)))
        {
            findings.Add(DestructiveFindings.Delete, detail, recursive: true);
            return;
        }
        if (program == "rsync" && args.Any(a => a.Text.StartsWith("--delete", StringComparison.Ordinal) || a.Text == "--remove-source-files"))
        {
            findings.Add(DestructiveFindings.Delete, detail, recursive: true);
            return;
        }

        var operands = new List<ShellWord>();
        ShellWord? destination = null;
        bool noClobber = false;
        bool afterDashes = false;
        bool cmdStyle = CmdStylePrograms.Contains(program);
        bool powerShell = PowerShellPrograms.Contains(program);

        for (int i = 0; i < args.Count; i++)
        {
            var word = args[i];
            var t = word.Text;
            if (afterDashes) { operands.Add(word); continue; }
            if (t == "--") { afterDashes = true; continue; }

            if (powerShell && t.StartsWith('-'))
            {
                var name = t.ToLowerInvariant();
                bool isDestination = name.Length >= 2 && "-destination".StartsWith(name, StringComparison.Ordinal);
                bool isPath = name is "-path" or "-literalpath" or "-lp" or "-pspath";
                if ((isDestination || isPath) && i + 1 < args.Count)
                {
                    if (isDestination) destination = args[i + 1];
                    else operands.Insert(0, args[i + 1]);
                    i++;
                }
                continue;
            }

            if (!powerShell && !cmdStyle && t.StartsWith('-') && t.Length > 1)
            {
                if (t is "-t" && i + 1 < args.Count) { destination = args[++i]; continue; }
                if (t.StartsWith("--target-directory=", StringComparison.Ordinal))
                {
                    destination = word with { Text = t["--target-directory=".Length..] };
                    continue;
                }
                if (t is "--no-clobber" or "--update=none" || (t[1] != '-' && t.Contains('n'))) noClobber = true;
                continue;
            }

            if (cmdStyle && t.StartsWith('/') && t.Length <= 6) continue;
            operands.Add(word);
        }

        if (noClobber) return;
        if (destination is null)
        {
            if (operands.Count < 2) return;
            destination = operands[^1];
            operands.RemoveAt(operands.Count - 1);
        }

        if (state.FromStdin || destination.IsUncertain)
        {
            findings.Add(DestructiveFindings.Unsure, detail, recursive: destination.HasGlob);
            return;
        }

        if (!state.IsDirectory(destination))
        {
            if (state.Exists(destination)) findings.Add(DestructiveFindings.Move, detail);
            return;
        }

        foreach (var source in operands)
        {
            if (source.IsUncertain)
            {
                findings.Add(DestructiveFindings.Unsure, detail, recursive: source.HasGlob);
                return;
            }
            if (destination.Readings.Any(d => state.Paths.Exists(d.TrimEnd('/', '\\') + "/" + BaseName(source.Text))))
            {
                findings.Add(DestructiveFindings.Move, detail);
                return;
            }
        }
    }

    private static string BaseName(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        int slash = Math.Max(trimmed.LastIndexOf('/'), trimmed.LastIndexOf('\\'));
        return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
    }
}
