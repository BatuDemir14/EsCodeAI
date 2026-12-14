using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// The per-program rules of <see cref="DestructiveCommandClassifier"/>: which programs delete (always), which
/// overwrite or move onto existing targets (checked against the file system), the git subcommands that discard
/// work, <c>find -delete</c> / <c>find -exec rm</c>, and inline interpreter code that calls a delete API.
/// </summary>
internal static class DestructiveProgramRules
{
    private static readonly HashSet<string> Deleters = new(StringComparer.OrdinalIgnoreCase)
    {
        "rm", "rmdir", "unlink", "shred", "srm", "wipe", "rimraf", "del-cli", "trash", "trash-put", "gio",
        "remove-item", "ri", "del", "erase", "rd", "remove-itemproperty"
    };

    private static readonly HashSet<string> Truncators = new(StringComparer.OrdinalIgnoreCase)
    {
        "truncate", "clear-content", "clc", "clear-item"
    };

    private static readonly HashSet<string> MoversAndCopiers = new(StringComparer.OrdinalIgnoreCase)
    {
        "mv", "move", "move-item", "mi", "cp", "copy", "copy-item", "cpi", "xcopy", "robocopy", "rsync"
    };

    private static readonly HashSet<string> Interpreters = new(StringComparer.OrdinalIgnoreCase)
    {
        "python", "python3", "py", "node", "deno", "bun", "ruby", "perl", "php"
    };

    private static readonly Regex DeleteApi = new(
        @"rmtree|rmSync|rmdirSync|unlinkSync|\bunlink\s*\(|os\.remove|os\.rmdir|removedirs|fs\.rm\s*\(|fs\.promises\.rm|rimraf|Remove-Item|truncate|writeFileSync|shutil\.move|File\.delete|FileUtils\.rm|\bsystem\s*\(|subprocess|child_process|exec(Sync)?\s*\(",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static void Apply(string program, List<ShellWord> words, string raw, PathProbe paths, DestructiveFindings findings, bool fromStdin, int depth)
    {
        var detail = DestructiveCommandClassifier.Shorten(raw);
        var args = words.Skip(1).ToList();

        if (Deleters.Contains(program))
        {
            // "gio trash x" deletes, "gio info x" does not.
            if (program == "gio" && (args.Count == 0 || args[0].Text is not ("trash" or "remove"))) return;
            findings.Add(DestructiveFindings.Delete, detail, IsRecursiveDelete(args) || args.Any(a => a.HasGlob) || fromStdin);
            return;
        }

        if (Truncators.Contains(program))
        {
            findings.Add(DestructiveFindings.Overwrite, detail, args.Any(a => a.HasGlob));
            return;
        }

        if (MoversAndCopiers.Contains(program))
        {
            MoveRules.Check(program, args, detail, paths, findings, fromStdin);
            return;
        }

        switch (program)
        {
            case "git":
                GitRules.Check(args, detail, paths, findings);
                return;
            case "find":
                CheckFind(args, raw, paths, findings, depth);
                return;
            case "tee" or "tee-object" or "set-content" or "out-file" or "new-item" or "ni" or "dd":
                WriteRules.Check(program, args, detail, paths, findings, fromStdin);
                return;
        }

        if (Interpreters.Contains(program))
        {
            CheckInlineCode(args, detail, findings);
        }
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

    private static void CheckFind(List<ShellWord> args, string raw, PathProbe paths, DestructiveFindings findings, int depth)
    {
        for (int i = 0; i < args.Count; i++)
        {
            var t = args[i].Text;
            if (t == "-delete")
            {
                findings.Add(DestructiveFindings.Delete, DestructiveCommandClassifier.Shorten(raw), recursive: true);
                continue;
            }
            if (t is "-exec" or "-execdir" or "-ok" or "-okdir")
            {
                int end = i + 1;
                while (end < args.Count && args[end].Text is not (";" or "+")) end++;
                var inner = args.GetRange(i + 1, end - i - 1)
                    .Select(w => w.Text == "{}" ? w with { HasGlob = true } : w)
                    .ToList();
                var nested = new DestructiveFindings();
                if (inner.Count > 0) DestructiveCommandClassifier.CheckWords(inner, raw, paths, nested, depth + 1);
                if (nested.Any) findings.Add(DestructiveFindings.Delete, DestructiveCommandClassifier.Shorten(raw), recursive: true);
                i = end;
            }
        }
    }

    private static void CheckInlineCode(List<ShellWord> args, string detail, DestructiveFindings findings)
    {
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (args[i].Text is "-c" or "-e" or "--eval" or "-r" or "-E" or "-p" or "--print" &&
                DeleteApi.IsMatch(args[i + 1].Text))
            {
                findings.Add(DestructiveFindings.Delete, detail);
                return;
            }
        }
    }
}
