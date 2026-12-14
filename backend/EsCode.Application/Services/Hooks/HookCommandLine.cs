using System.Text;

namespace EsCode.Application.Services.Hooks;

/// <summary>
/// Turns a configured command into a program and an argument array without a shell: words are split on white
/// space, double or single quotes group a word (the quotes are removed), nothing else is special. Placeholders
/// (<c>$ESCODE_FILE_PATH</c> or <c>${ESCODE_FILE_PATH}</c>, and the same for <c>ESCODE_TOOL_NAME</c>,
/// <c>ESCODE_WORKSPACE</c>) inside a word are replaced by the value, which stays part of that one argument.
/// </summary>
public static class HookCommandLine
{
    public static readonly IReadOnlyList<string> PlaceholderNames = ["ESCODE_FILE_PATH", "ESCODE_TOOL_NAME", "ESCODE_WORKSPACE"];

    /// <summary>Program names that interpret their input as a command line; a project hook may not use them.</summary>
    private static readonly HashSet<string> ShellPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "sh", "bash", "zsh", "dash", "ksh", "fish", "csh", "tcsh", "ash", "busybox", "cmd", "powershell", "pwsh",
        "wsl", "env", "xargs", "sudo", "doas", "su", "osascript", "eval", "exec", "nohup", "start", "script"
    };

    private static readonly string[] ShellScriptExtensions = [".cmd", ".bat", ".ps1", ".vbs", ".js", ".wsf", ".com"];

    /// <summary>Splits <paramref name="commandLine"/> into words; false on an unclosed quote or an empty line.</summary>
    public static bool TrySplit(string commandLine, out List<string> words)
    {
        words = [];
        var current = new StringBuilder();
        bool inWord = false;
        char quote = '\0';
        foreach (var c in commandLine)
        {
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                else current.Append(c);
                continue;
            }
            if (c is '"' or '\'')
            {
                quote = c;
                inWord = true;
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                if (inWord) words.Add(current.ToString());
                current.Clear();
                inWord = false;
                continue;
            }
            current.Append(c);
            inWord = true;
        }
        if (quote != '\0') return false;
        if (inWord) words.Add(current.ToString());
        return words.Count > 0;
    }

    public static string Substitute(string word, IReadOnlyDictionary<string, string> values)
    {
        if (!word.Contains('$', StringComparison.Ordinal)) return word;
        foreach (var name in PlaceholderNames)
        {
            var value = values.TryGetValue(name, out var v) ? v : string.Empty;
            word = word.Replace("${" + name + "}", value, StringComparison.Ordinal);
            word = word.Replace("$" + name, value, StringComparison.Ordinal);
        }
        return word;
    }

    /// <summary>True when <paramref name="program"/> is a shell or a script a shell would run (refused for project hooks).</summary>
    public static bool IsShellProgram(string program)
    {
        var name = Path.GetFileName(program.Replace('\\', '/').TrimEnd('/'));
        var extension = Path.GetExtension(name);
        if (ShellScriptExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) return true;
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return ShellPrograms.Contains(name);
    }
}
