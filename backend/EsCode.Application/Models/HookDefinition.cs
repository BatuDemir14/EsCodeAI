namespace EsCode.Application.Models;

/// <summary>
/// One hook from a <c>hooks.json</c> file, validated. Without <see cref="Args"/> the <see cref="Command"/> is split
/// into words (quotes group, no shell); with <see cref="Args"/> it is the program and the arguments are taken as
/// they are. <see cref="Shell"/> runs <see cref="Command"/> through the platform shell and is only accepted in the
/// user's own file. Placeholders <c>$ESCODE_FILE_PATH</c>, <c>$ESCODE_TOOL_NAME</c> and <c>$ESCODE_WORKSPACE</c>
/// inside a word are replaced by the value as one argument; nothing is ever interpreted by a shell unless
/// <see cref="Shell"/> is set, in which case the values arrive as environment variables only.
/// </summary>
/// <param name="Key">Stable key of the definition (hash of its fields and origin); used to enable/disable it.</param>
/// <param name="RootPath">Real path of the workspace root the file belongs to; null for user hooks.</param>
public sealed record HookDefinition(
    string Event,
    string? Matcher,
    string Command,
    IReadOnlyList<string>? Args,
    bool Shell,
    string? Cwd,
    IReadOnlyDictionary<string, string> Env,
    int TimeoutSeconds,
    string Source,
    string? RootPath,
    string Key)
{
    /// <summary>The command line as shown to the user (command and arguments).</summary>
    public string DisplayCommand => Args is { Count: > 0 }
        ? $"{Command} {string.Join(' ', Args.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a))}"
        : Command;
}
