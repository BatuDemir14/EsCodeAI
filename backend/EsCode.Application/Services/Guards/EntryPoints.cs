namespace EsCode.Application.Services.Guards;

/// <summary>The exact build/test entry points of <see cref="StrictSafeCommands"/>, each with its small argument allowlist.</summary>
internal static class EntryPoints
{
    private static readonly HashSet<string> Verbosity = new(StringComparer.Ordinal) { "q", "quiet", "m", "minimal", "n", "normal" };
    private static readonly HashSet<string> Configuration = new(StringComparer.Ordinal) { "Debug", "Release" };

    public static bool Matches(string program, List<string> args) => program switch
    {
        "npm" => args is ["test"] or ["run", "test"] or ["run", "build"] or ["run", "lint"] or ["run", "typecheck"],
        "dotnet" => args.Count >= 1 && args[0] is "build" or "test" && Dotnet(args.Skip(1).ToList()),
        "pytest" => Pytest(args),
        "python" or "python3" => Python(args),
        "node" => args.Count >= 1 && (args[0] == "--check" ? args.Count == 2 && IsSourceFile(args[1]) : args[0] == "--test" && args.Skip(1).All(IsSourceFile)),
        "npx" => args is ["tsc", "--noEmit"],
        "cargo" => args is ["test"] or ["build"] or ["check"],
        "go" => args is ["test", "./..."] or ["build", "./..."] or ["vet", "./..."],
        _ => false
    };

    private static bool Dotnet(List<string> args)
    {
        bool project = false;
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a is "--no-build" or "--no-restore" or "--nologo") continue;
            if (a == "--filter" && i + 1 < args.Count && SafeValue(args[i + 1])) { i++; continue; }
            if (a is "-v" or "--verbosity" && i + 1 < args.Count && Verbosity.Contains(args[i + 1])) { i++; continue; }
            if (a is "-c" or "--configuration" && i + 1 < args.Count && Configuration.Contains(args[i + 1])) { i++; continue; }
            if (!project && StrictSafeCommands.IsRelativePath(a) && a.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '/'))
            {
                project = true;
                continue;
            }
            return false;
        }
        return true;
    }

    private static bool Pytest(List<string> args)
    {
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a is "-q" or "-x" or "-v") continue;
            if (a == "-k" && i + 1 < args.Count && SafeValue(args[i + 1])) { i++; continue; }
            if (!IsSourceFile(a)) return false;
        }
        return true;
    }

    private static bool Python(List<string> args)
    {
        if (args.Count < 2 || args[0] != "-m") return false;
        var rest = args.Skip(2).ToList();
        return args[1] switch
        {
            "pytest" => Pytest(rest),
            "unittest" => rest.All(a => a == "-v"),
            "py_compile" => rest.Count > 0 && rest.All(IsSourceFile),
            _ => false
        };
    }

    /// <summary>A relative path made of plain characters (no option, no shell or option syntax).</summary>
    private static bool IsSourceFile(string arg) =>
        StrictSafeCommands.IsRelativePath(arg) && arg.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or '/' or '\\' or ' ');

    /// <summary>A filter/keyword value: no option-looking or path-escaping text.</summary>
    private static bool SafeValue(string value) => value.Length > 0 && !value.StartsWith('-');
}
