using System.Text.Json;
using System.Text.Json.Nodes;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// Package managers (deny direction). <c>npm run x</c>/<c>npm test</c> (also <c>pnpm</c>/<c>yarn</c>/<c>bun</c>, incl. the
/// <c>yarn x</c> shorthand) are judged by the script body in <c>package.json</c> of the working directory (with its
/// <c>pre</c>/<c>post</c> scripts), so a test script that deletes makes even <c>npm test</c> ask; when the body cannot be
/// read the command is unsure. Removing a dependency (<c>npm uninstall</c> …) is a deletion. Read-only queries report
/// nothing; other subcommands are unsure.
/// </summary>
internal static class PackageScriptRules
{
    private static readonly HashSet<string> Managers = new(StringComparer.OrdinalIgnoreCase) { "npm", "pnpm", "yarn", "bun" };

    private static readonly HashSet<string> Removers = new(StringComparer.Ordinal)
    {
        "uninstall", "remove", "rm", "r", "un", "unlink", "prune", "dedupe"
    };

    private static readonly HashSet<string> ReadOnly = new(StringComparer.Ordinal)
    {
        "-v", "--version", "version", "ls", "list", "ll", "la", "view", "info", "show", "outdated", "why", "explain",
        "help", "--help", "-h", "root", "bin", "prefix", "search", "audit", "doctor", "whoami", "ping", "fund"
    };

    private static readonly HashSet<string> YarnBuiltins = new(StringComparer.Ordinal)
    {
        "add", "install", "upgrade", "up", "init", "create", "dlx", "exec", "global", "cache", "config", "set", "workspace", "workspaces", "pack", "publish", "link"
    };

    public static bool TryApply(string program, List<ShellWord> words, string raw, WalkState state)
    {
        if (!Managers.Contains(program)) return false;
        // Any flag beyond a tiny allowlist could pick another folder, package or workspace (--prefix, -C, --cwd, -w,
        // --workspace(s), --filter, -r, --dir, -g, abbreviations …): package.json here may not be what runs. Unsure.
        var flags = words.Skip(1).Select(w => w.Text).Where(IsLocationFlag).ToList();
        if (flags.Count > 0)
        {
            state.Unsure($"'{program}' bayraklarla çalışıyor ({string.Join(' ', flags.Take(3))}); hangi betiğin çalışacağı denetlenemiyor", raw);
            return true;
        }
        var args = words.Skip(1).Where(w => !w.Text.StartsWith('-') || w.Text is "-v" or "--version" or "-h" or "--help").ToList();
        if (args.Count == 0) return true;
        var sub = args[0].Text;

        if (Removers.Contains(sub))
        {
            state.Findings.Add(DestructiveFindings.Delete, DestructiveCommandClassifier.Shorten(raw));
            return true;
        }
        if (ReadOnly.Contains(sub)) return true;

        string? script = sub is "run" or "run-script" or "rum" or "urn"
            ? args.ElementAtOrDefault(1)?.Text
            : program == "yarn" && !YarnBuiltins.Contains(sub) ? sub
            : sub is "start" or "stop" or "restart" or "test" or "t" or "tst" ? sub
            : null;

        // Other subcommands (install, ci, add, exec …) have no script body to inspect here: they report nothing and are
        // left to the normal approval (they are never provably safe), where a user allowlist entry may relax them.
        if (script is null) return true;

        var scripts = ReadScripts(state);
        if (scripts is null || !scripts.ContainsKey(script))
        {
            state.Unsure($"'{script}' betiğinin içeriği package.json'da okunamadı", raw);
            return true;
        }
        foreach (var name in new[] { "pre" + script, script, "post" + script })
        {
            if (scripts.TryGetValue(name, out var text)) DestructiveCommandClassifier.Walk(text, state.Nested(ShellDialect.Unknown));
        }
        return true;
    }

    /// <summary>The only flags a package-manager command may carry and still be inspected/known; everything else is unsure.</summary>
    private static readonly HashSet<string> AllowedFlags = new(StringComparer.Ordinal)
    {
        "--no-audit", "--no-fund", "--silent", "--quiet", "--no-progress", "--ci", "-v", "--version", "-h", "--help"
    };

    /// <summary>
    /// Deny by default: any flag not on <see cref="AllowedFlags"/> (location or package selection such as --prefix, -C,
    /// -Cdir, --cwd, -w/-wpkg, --workspace(s), --ws, --filter/-Fpkg, -r, --dir, -g, --if-present, --iwr, any npm
    /// abbreviation …) makes the command unsure.
    /// </summary>
    private static bool IsLocationFlag(string word) =>
        word.StartsWith('-') && !AllowedFlags.Contains(word) && !word.StartsWith("--loglevel=", StringComparison.Ordinal);

    private static Dictionary<string, string>? ReadScripts(WalkState state)
    {
        var text = state.Paths.ReadText?.Invoke("package.json");
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root || root["scripts"] is not JsonObject scripts) return null;
            return scripts.Where(p => p.Value is JsonValue)
                .ToDictionary(p => p.Key, p => p.Value!.GetValue<string>(), StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
