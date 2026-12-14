namespace EsCode.Application.Services.Guards;

/// <summary>
/// <c>git</c>, failing closed. Global options are parsed: <c>-c alias.x=!cmd</c> runs shell text (walked); <c>-c</c> with
/// a command-valued key (<c>core.pager</c>, <c>core.sshCommand</c>, <c>core.editor</c>, <c>core.fsmonitor</c>,
/// <c>core.hooksPath</c>, <c>diff.external</c>, <c>*.textconv</c>, <c>filter.*</c>, <c>credential.helper</c>,
/// <c>sequence.editor</c>, <c>gpg.program</c>, <c>pager.*</c> …), <c>--exec-path</c> and <c>--config-env</c> are unsure.
/// Subcommands: the ones that discard work are reported (<c>clean</c>, <c>reset --hard</c>, <c>checkout</c> of paths,
/// <c>restore</c>, <c>rm</c>, <c>switch -f</c>, <c>stash drop/clear</c>, <c>reflog expire/delete</c>, <c>gc --prune</c>…);
/// read-only and staging subcommands are safe; subcommands that run hooks (<c>commit</c>, <c>merge</c>, <c>rebase</c>,
/// <c>push</c>, <c>pull</c>, <c>checkout</c>/<c>switch</c> of a branch …) and anything else (possibly a user alias) are unsure.
/// </summary>
internal static class GitRules
{
    private static readonly HashSet<string> SafeSubcommands = new(StringComparer.Ordinal)
    {
        "status", "diff", "log", "show", "branch", "rev-parse", "ls-files", "ls-tree", "blame", "describe", "tag",
        "remote", "grep", "shortlog", "fetch", "add", "init", "cat-file", "help", "version", "rev-list", "show-ref",
        "for-each-ref", "name-rev", "merge-base", "whatchanged", "count-objects", "check-ignore", "diff-tree", "diff-files", "diff-index"
    };

    private static readonly HashSet<string> HookRunning = new(StringComparer.Ordinal)
    {
        "commit", "merge", "rebase", "push", "pull", "am", "cherry-pick", "revert", "checkout", "switch", "clone", "worktree", "submodule", "apply"
    };

    private static readonly string[] CommandKeys =
    [
        "core.pager", "core.sshcommand", "core.editor", "core.fsmonitor", "core.hookspath", "core.askpass", "core.gitproxy",
        "diff.external", "credential.helper", "sequence.editor", "gpg.program", "gpg.ssh.program", "gpg.x509.program",
        "sendemail.", "pager.", "filter.", "diff.tool", "merge.tool", "difftool.", "mergetool.", "uploadpack.packobjectshook",
        "include.", "includeif.", "remote.", "url.", "protocol.", "http.", "ssh.", "init.templatedir", "core.worktree"
    ];

    public static void Check(List<ShellWord> args, string raw, WalkState state)
    {
        var detail = DestructiveCommandClassifier.Shorten(raw);
        int i = 0;
        while (i < args.Count && args[i].Text.StartsWith('-'))
        {
            var t = args[i].Text;
            if (t == "-c")
            {
                if (i + 1 >= args.Count || !CheckConfig(args[i + 1], raw, state)) return;
                i += 2;
                continue;
            }
            if (t.StartsWith("--exec-path", StringComparison.Ordinal) || t.StartsWith("--config-env", StringComparison.Ordinal))
            {
                state.Unsure("git yürütme yolu veya yapılandırması komut satırından değiştiriliyor", raw);
                return;
            }
            i += t is "-C" or "--git-dir" or "--work-tree" or "--namespace" ? 2 : 1;
        }
        if (i >= args.Count) return;

        var sub = args[i].Text.ToLowerInvariant();
        var rest = args.Skip(i + 1).ToList();
        var texts = rest.Select(a => a.Text).ToList();

        switch (sub)
        {
            case "clean":
                bool dryRun = texts.Any(t => t is "--dry-run" || (t.StartsWith('-') && !t.StartsWith("--", StringComparison.Ordinal) && t.Contains('n')));
                if (!dryRun) state.Findings.Add(DestructiveFindings.GitDiscard, detail, recursive: true);
                return;
            case "reset":
                if (texts.Contains("--hard") || texts.Contains("--merge") || texts.Contains("--keep")) state.Findings.Add(DestructiveFindings.GitDiscard, detail, recursive: true);
                return;
            case "checkout":
                if (CheckoutDiscards(rest, state)) state.Findings.Add(DestructiveFindings.GitDiscard, detail, recursive: WholeTree(rest));
                else state.Unsure("git checkout kancaları (hooks) çalıştırabilir", raw);
                return;
            case "restore":
                bool staged = texts.Any(t => t is "--staged" or "-S");
                bool worktree = texts.Any(t => t is "--worktree" or "-W");
                if (!staged || worktree) state.Findings.Add(DestructiveFindings.GitDiscard, detail, recursive: WholeTree(rest));
                return;
            case "rm":
                if (!texts.Contains("--cached")) state.Findings.Add(DestructiveFindings.Delete, detail, recursive: texts.Contains("-r") || texts.Contains("-rf") || rest.Any(a => a.HasGlob));
                return;
            case "mv":
                if (texts.Any(t => t is "-f" or "--force")) state.Findings.Add(DestructiveFindings.Move, detail);
                return;
            case "switch" when texts.Any(t => t is "-f" or "--force" or "--discard-changes"):
            case "stash" when texts.FirstOrDefault() is "drop" or "clear":
            case "reflog" when texts.FirstOrDefault() is "expire" or "delete":
            case "gc" or "prune":
                state.Findings.Add(DestructiveFindings.GitDiscard, detail);
                return;
            case "stash" or "reflog":
                return;
            case "config":
                if (!texts.Any(t => t is "--get" or "--get-all" or "--get-regexp" or "--list" or "-l" or "--show-origin" or "--name-only"))
                {
                    state.Unsure("git yapılandırması değiştiriliyor (takma ad veya komut çalıştıran ayar olabilir)", raw);
                }
                return;
        }

        if (SafeSubcommands.Contains(sub)) return;
        state.Unsure(HookRunning.Contains(sub)
            ? $"'git {sub}' kancaları (hooks) çalıştırabilir"
            : $"'git {sub}' tanınmıyor (kullanıcı takma adı olabilir)", raw);
    }

    /// <summary>False when the value makes git run a command whose effect is unknown (reported unsure).</summary>
    private static bool CheckConfig(ShellWord pair, string raw, WalkState state)
    {
        if (pair.IsUncertain)
        {
            state.Unsure("git -c değeri çalışma anında belirleniyor", raw);
            return false;
        }
        int eq = pair.Text.IndexOf('=');
        var key = (eq < 0 ? pair.Text : pair.Text[..eq]).ToLowerInvariant();
        var value = eq < 0 ? string.Empty : pair.Text[(eq + 1)..];

        if (key.StartsWith("alias.", StringComparison.Ordinal))
        {
            if (value.TrimStart().StartsWith('!')) DestructiveCommandClassifier.Walk(value.TrimStart()[1..], state.Nested(ShellDialect.Posix));
            return true;
        }
        if (CommandKeys.Any(k => k.EndsWith('.') ? key.StartsWith(k, StringComparison.Ordinal) : key == k) || key.EndsWith(".textconv", StringComparison.Ordinal) || key.EndsWith(".command", StringComparison.Ordinal))
        {
            state.Unsure($"git -c {key} bir komut çalıştırabilir", raw);
            return false;
        }
        return true;
    }

    private static bool CheckoutDiscards(List<ShellWord> rest, WalkState state)
    {
        var texts = rest.Select(a => a.Text).ToList();
        if (texts.Contains("--") || texts.Any(t => t is "-f" or "--force" or "-p" or "--patch" or ".")) return true;
        if (texts.Any(t => t is "-b" or "-B" or "--orphan")) return false;
        return rest.Where(a => !a.Text.StartsWith('-')).Any(a => a.IsUncertain || state.Exists(a));
    }

    private static bool WholeTree(List<ShellWord> args) => args.Any(a => a.Text is "." or ":/" || a.HasGlob);
}
