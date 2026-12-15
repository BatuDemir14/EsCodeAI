using System.Text.RegularExpressions;
using EsCode.Application.Models;

namespace EsCode.Application.Services.Commands;

/// <summary>Command names, the <c>/name arguments</c> syntax of a prompt and <c>$ARGUMENTS</c> expansion.</summary>
public static class SlashCommandText
{
    public const int MaxNameLength = 40;

    /// <summary>
    /// Names of the built-in commands (prompt and app commands alike). A custom command file with one of
    /// these names is skipped, so a project cannot replace what <c>/clear</c> or <c>/review</c> does.
    /// </summary>
    public static readonly IReadOnlySet<string> ReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "clear", "compact", "model", "mode", "index", "help", "review", "init"
    };

    private static readonly Regex NamePattern = new(
        @"^[a-z0-9][a-z0-9_-]{0,39}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex InvocationPattern = new(
        @"^/(?<name>(?:workspace:)?[A-Za-z0-9][A-Za-z0-9_-]{0,39})(?=\s|$)(?<args>[\s\S]*)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>The command name of a file name (<c>Fix-Tests.md</c> → <c>fix-tests</c>), or null when it is not a valid name.</summary>
    public static string? NameFromFileName(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        return NamePattern.IsMatch(name) ? name : null;
    }

    /// <summary>Splits <c>/name arguments</c>; false for any text that does not start with a command name.</summary>
    public static bool TryParseInvocation(string? prompt, out string name, out string arguments)
    {
        name = string.Empty;
        arguments = string.Empty;
        if (string.IsNullOrWhiteSpace(prompt)) return false;
        var match = InvocationPattern.Match(prompt.TrimStart());
        if (!match.Success) return false;
        name = match.Groups["name"].Value.ToLowerInvariant();
        arguments = match.Groups["args"].Value.Trim();
        return true;
    }

    /// <summary>
    /// Replaces every <c>$ARGUMENTS</c> by the arguments; a template without the placeholder gets the arguments
    /// appended after a blank line, so nothing the user typed is lost.
    /// </summary>
    public static string Expand(string template, string arguments)
    {
        arguments = arguments.Trim();
        if (template.Contains(SlashCommand.ArgumentsPlaceholder, StringComparison.Ordinal))
        {
            return template.Replace(SlashCommand.ArgumentsPlaceholder, arguments, StringComparison.Ordinal).Trim();
        }
        return arguments.Length == 0 ? template.Trim() : $"{template.Trim()}\n\n{arguments}";
    }
}
