using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// Language runtimes (deny direction): inline code that calls a delete/overwrite API is a deletion; any other inline
/// code, and running a script FILE or module, is reported unsure (its content is not inspected). Version queries and
/// syntax checks report nothing. Whether a command may skip the prompt is decided by <see cref="StrictSafeCommands"/>.
/// </summary>
internal static class InterpreterRules
{
    private static readonly HashSet<string> Interpreters = new(StringComparer.OrdinalIgnoreCase)
    {
        "python", "python3", "py", "node", "deno", "bun", "ruby", "perl", "php", "pwsh-preview", "java", "dotnet-script", "tsx", "ts-node"
    };

    private static readonly HashSet<string> InlineFlags = new(StringComparer.Ordinal)
    {
        "-c", "-e", "--eval", "-p", "--print", "-r", "-E", "eval"
    };

    private static readonly Regex DeleteApi = new(
        @"rmtree|rmSync|rmdirSync|unlinkSync|\bunlink\s*\(|os\.remove|os\.rmdir|removedirs|fs\.rm\s*\(|fs\.promises\.rm|rimraf|Remove-Item|truncate|writeFileSync|shutil\.move|File\.delete|FileUtils\.rm|\.unlink\(",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool TryApply(string program, List<ShellWord> words, string raw, WalkState state)
    {
        if (!Interpreters.Contains(program)) return false;
        var args = words.Skip(1).ToList();

        if (args.Count == 1 && args[0].Text is "-v" or "--version" or "-V" or "--help" or "-h") return true;
        if (program == "node" && args.Count >= 1 && args[0].Text is "--check" or "-c" or "--test") return true;
        if (program is "python" or "python3" or "py" && args.Count >= 2 && args[0].Text == "-m" && args[1].Text is "unittest" or "pytest") return true;
        if (program is "python" or "python3" or "py" && args.Count >= 2 && args[0].Text == "-m" && args[1].Text == "py_compile") return true;

        for (int i = 0; i < args.Count - 1; i++)
        {
            if (!InlineFlags.Contains(args[i].Text)) continue;
            if (DeleteApi.IsMatch(args[i + 1].Text))
            {
                state.Findings.Add(DestructiveFindings.Delete, DestructiveCommandClassifier.Shorten(raw));
            }
            else
            {
                state.Unsure("Satır içi kod çalıştırılıyor; ne yaptığı denetlenemiyor", raw);
            }
            return true;
        }

        state.Unsure($"'{program}' bir betik dosyası ya da modül çalıştırıyor; içeriği görülemiyor", raw);
        return true;
    }
}
