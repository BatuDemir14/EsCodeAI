using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// What <see cref="DestructiveCommandClassifier"/> positively knows to be harmless.
/// <para><b>Known build/test/install entry points</b> (<see cref="EntryPoints"/>): trusted whatever project scripts or
/// build files they run, so normal task work stays free of prompts. This is the existing <c>auto_build</c> list
/// (<c>dotnet build</c>, <c>dotnet test</c>, <c>npm run build</c>, <c>npm test</c>, <c>npm run typecheck</c>,
/// <c>npm run lint</c>, <c>npx tsc --noEmit</c>, <c>node --check</c>, <c>python -m py_compile</c>, <c>pytest</c>) plus the
/// same kind of commands for the other toolchains and package installs.</para>
/// <para><b>Safe programs</b>: read-only inspection and harmless creation (<c>mkdir</c>, <c>touch</c>) commands; a few
/// need their arguments checked (<c>sed</c> without <c>-i</c> and only print/substitute scripts, <c>awk</c> programs
/// without <c>system</c>/redirection, <c>sort</c> without <c>-o</c>, <c>uniq</c> with one operand, <c>curl</c> without
/// output files).</para>
/// </summary>
internal static class SafeCommands
{
    public static readonly string[] EntryPoints =
    [
        "dotnet build", "dotnet test", "dotnet restore", "dotnet --info", "dotnet --version", "dotnet --list-sdks",
        "npm test", "npm t", "npm run test", "npm run build", "npm run typecheck", "npm run lint", "npm install", "npm i", "npm ci",
        "pnpm test", "pnpm run test", "pnpm run build", "pnpm install", "pnpm i",
        "yarn test", "yarn build", "yarn install", "yarn",
        "bun test", "bun install",
        "npx tsc --noEmit", "tsc --noEmit", "node --check", "node --test",
        "python -m py_compile", "python3 -m py_compile", "python -m unittest", "python3 -m unittest",
        "python -m pytest", "python3 -m pytest", "pytest",
        "cargo build", "cargo test", "cargo check", "go build", "go test", "go vet"
    ];

    private static readonly HashSet<string> AlwaysSafe = new(StringComparer.OrdinalIgnoreCase)
    {
        "cat", "ls", "dir", "echo", "printf", "pwd", "head", "tail", "wc", "grep", "egrep", "fgrep", "rg", "ag", "ack",
        "which", "where", "whereis", "whoami", "id", "date", "true", "false", "test", "[", "diff", "cmp", "file", "stat",
        "du", "df", "tree", "uname", "hostname", "sleep", "basename", "dirname", "realpath", "readlink", "nl", "jq",
        "column", "cut", "tr", "paste", "comm", "md5sum", "sha1sum", "sha256sum", "shasum", "md5", "cd", "pushd", "popd",
        "type", "more", "less", "printenv", "mkdir", "md", "touch", "exit", "clear", "cls", "findstr", "seq", "yes", "expr",
        "get-childitem", "gci", "get-content", "gc", "get-location", "gl", "write-output", "write", "write-host",
        "select-string", "sls", "get-item", "gi", "test-path", "measure-object", "measure", "select-object", "select",
        "sort-object", "format-table", "ft", "format-list", "fl", "out-string", "out-host", "out-null", "get-command",
        "gcm", "resolve-path", "split-path", "join-path", "get-date", "get-process", "get-help", "get-filehash", "set-location", "sl", "add-content", "ac"
    };

    private static readonly Regex SimpleSedScript = new(
        @"^([0-9,$]*[pdq]|/[^/]*/[pdq]?|s(.)(?:(?!\2).)*\2(?:(?!\2).)*\2[gip0-9]*|[0-9,$]+\{[^}]*\}|=)$",
        RegexOptions.CultureInvariant);

    /// <summary>True when the leading words of the command equal one of the trusted entry points.</summary>
    public static bool IsKnownEntryPoint(List<ShellWord> words)
    {
        if (words.Count == 0 || words.Any(w => w.IsUncertain)) return false;
        var first = DestructiveCommandClassifier.ProgramName(words[0]);
        foreach (var entry in EntryPoints)
        {
            var parts = entry.Split(' ');
            if (parts.Length > words.Count || !first.Equals(parts[0], StringComparison.OrdinalIgnoreCase)) continue;
            bool match = true;
            for (int i = 1; i < parts.Length && match; i++)
            {
                match = words[i].Text.Equals(parts[i], StringComparison.OrdinalIgnoreCase);
            }
            // A bare "yarn" installs; "yarn x" runs a script, which is judged by its body instead.
            if (match && (entry != "yarn" || words.Count == 1)) return true;
        }
        return false;
    }

    public static bool IsSafe(string program, List<ShellWord> args)
    {
        if (AlwaysSafe.Contains(program)) return true;
        var texts = args.Select(a => a.Text).ToList();
        return program switch
        {
            "sed" or "gsed" => texts.Where(t => !t.StartsWith('-')).Take(1).All(t => t.Split(';').All(part => SimpleSedScript.IsMatch(part.Trim())))
                               && !texts.Any(t => t.StartsWith("-f", StringComparison.Ordinal) || t == "--file"),
            "awk" or "gawk" or "mawk" => texts.Where(t => !t.StartsWith('-')).Take(1).All(p => !p.Contains("system", StringComparison.Ordinal) && !p.Contains('>') && !p.Contains('|') && !p.Contains("getline", StringComparison.Ordinal))
                               && !texts.Any(t => t.StartsWith("-f", StringComparison.Ordinal) || t.StartsWith("-i", StringComparison.Ordinal)),
            "sort" => !texts.Any(t => t.StartsWith("-o", StringComparison.Ordinal) || t.StartsWith("--output", StringComparison.Ordinal)),
            "uniq" => texts.Count(t => !t.StartsWith('-')) <= 1,
            "curl" => !texts.Any(t => t is "-o" or "-O" or "--output" or "--remote-name" or "--remote-name-all" or "-D" or "--dump-header" or "-c" or "--cookie-jar" or "-T" or "--upload-file" || t.StartsWith("--output", StringComparison.Ordinal) || (t.StartsWith('-') && !t.StartsWith("--", StringComparison.Ordinal) && (t.Contains('o') || t.Contains('O')))),
            _ => false
        };
    }
}
