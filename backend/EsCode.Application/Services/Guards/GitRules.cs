namespace EsCode.Application.Services.Guards;

/// <summary>
/// The git subcommands that throw work away: <c>clean</c> (unless <c>-n</c>/<c>--dry-run</c>), <c>reset --hard</c>,
/// <c>checkout</c> of paths (<c>--</c>, <c>.</c>, <c>-f</c>, or an argument that is an existing path), <c>restore</c>
/// (unless only <c>--staged</c>), <c>rm</c> (unless <c>--cached</c>), <c>switch -f</c>/<c>--discard-changes</c> and
/// <c>stash drop</c>/<c>stash clear</c>. Global options (<c>-C dir</c>, <c>-c key=value</c>, <c>--git-dir=…</c>) are skipped.
/// </summary>
internal static class GitRules
{
    public static void Check(List<ShellWord> args, string detail, PathProbe paths, DestructiveFindings findings)
    {
        int i = 0;
        while (i < args.Count && args[i].Text.StartsWith('-'))
        {
            i += args[i].Text is "-C" or "-c" or "--git-dir" or "--work-tree" or "--namespace" ? 2 : 1;
        }
        if (i >= args.Count) return;

        var sub = args[i].Text.ToLowerInvariant();
        var rest = args.Skip(i + 1).ToList();
        var texts = rest.Select(a => a.Text).ToList();

        switch (sub)
        {
            case "clean":
                bool dryRun = texts.Any(t => t is "--dry-run" || (t.StartsWith('-') && !t.StartsWith("--", StringComparison.Ordinal) && t.Contains('n')));
                if (!dryRun) findings.Add(DestructiveFindings.GitDiscard, detail, recursive: true);
                return;
            case "reset":
                if (texts.Contains("--hard") || texts.Contains("--merge")) findings.Add(DestructiveFindings.GitDiscard, detail, recursive: true);
                return;
            case "checkout":
                CheckCheckout(rest, detail, paths, findings);
                return;
            case "restore":
                bool staged = texts.Any(t => t is "--staged" or "-S");
                bool worktree = texts.Any(t => t is "--worktree" or "-W");
                if (!staged || worktree) findings.Add(DestructiveFindings.GitDiscard, detail, recursive: WholeTree(rest));
                return;
            case "rm":
                if (!texts.Contains("--cached"))
                {
                    findings.Add(DestructiveFindings.Delete, detail, recursive: texts.Contains("-r") || texts.Contains("-rf") || rest.Any(a => a.HasGlob));
                }
                return;
            case "switch":
                if (texts.Any(t => t is "-f" or "--force" or "--discard-changes")) findings.Add(DestructiveFindings.GitDiscard, detail);
                return;
            case "stash":
                if (texts.FirstOrDefault() is "drop" or "clear") findings.Add(DestructiveFindings.GitDiscard, detail);
                return;
        }
    }

    private static void CheckCheckout(List<ShellWord> rest, string detail, PathProbe paths, DestructiveFindings findings)
    {
        var texts = rest.Select(a => a.Text).ToList();
        if (texts.Contains("--") || texts.Any(t => t is "-f" or "--force" or "-p" or "--patch"))
        {
            findings.Add(DestructiveFindings.GitDiscard, detail, recursive: WholeTree(rest));
            return;
        }

        // "git checkout -b x" and "git checkout main" switch branches; an argument that is a path discards its changes.
        if (texts.Any(t => t is "-b" or "-B" or "--orphan")) return;
        foreach (var arg in rest.Where(a => !a.Text.StartsWith('-')))
        {
            if (arg.Text == "." || arg.IsUncertain || paths.Exists(arg.Text))
            {
                findings.Add(DestructiveFindings.GitDiscard, detail, recursive: WholeTree(rest));
                return;
            }
        }
    }

    private static bool WholeTree(List<ShellWord> args) =>
        args.Any(a => a.Text is "." or ":/" || a.HasGlob);
}
