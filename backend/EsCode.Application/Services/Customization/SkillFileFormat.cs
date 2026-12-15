using System.Text;

namespace EsCode.Application.Services.Customization;

/// <summary>
/// The <c>SKILL.md</c> format: optional front matter between two <c>---</c> lines with <c>name</c> (display name),
/// <c>command</c> (what the user types after '/') and <c>description</c> (other keys are ignored), then the Markdown
/// instructions. Without <c>command</c> the folder name is the slash command; files written by the IDE put the skill in
/// a folder named after its command.
/// </summary>
public static class SkillFileFormat
{
    public const int MaxDescriptionLength = 200;

    /// <summary>Front matter and body of a skill file; a file without front matter is all body.</summary>
    public static (string? Name, string? Description, string Body) Parse(string? text)
    {
        var (name, description, _, body) = ParseAll(text);
        return (name, description, body);
    }

    /// <summary>Front matter (name, description, command) and body of a skill file.</summary>
    public static (string? Name, string? Description, string? Command, string Body) ParseAll(string? text)
    {
        var lines = (text ?? string.Empty).TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        string? name = null, description = null, command = null;
        int bodyStart = 0;
        if (lines.Length > 1 && lines[0].TrimEnd() == "---")
        {
            int close = Array.FindIndex(lines, 1, l => l.TrimEnd() == "---");
            if (close > 0)
            {
                for (int i = 1; i < close; i++)
                {
                    var line = lines[i];
                    var colon = line.IndexOf(':');
                    if (colon <= 0) continue;
                    var key = line[..colon].Trim().ToLowerInvariant();
                    var value = Unquote(line[(colon + 1)..].Trim());
                    if (key == "name") name = value;
                    else if (key == "description") description = value;
                    else if (key == "command") command = value;
                }
                bodyStart = close + 1;
            }
        }

        var body = string.Join('\n', lines.Skip(bodyStart)).Trim();
        return (Blank(name), Blank(description), Blank(command), body);
    }

    /// <summary>A complete <c>SKILL.md</c>: front matter (name, description), a blank line, the instructions.</summary>
    public static string Compose(string name, string description, string instructions) =>
        Compose(name, null, description, instructions);

    /// <summary>
    /// A complete <c>SKILL.md</c> with a display <paramref name="name"/> and, when it differs from the name, the slash
    /// <paramref name="command"/>: front matter, a blank line, the instructions.
    /// </summary>
    public static string Compose(string name, string? command, string description, string instructions)
    {
        var sb = new StringBuilder();
        sb.Append("---\n");
        sb.Append("name: ").Append(OneLine(name)).Append('\n');
        if (!string.IsNullOrWhiteSpace(command) && !string.Equals(OneLine(command), OneLine(name), StringComparison.Ordinal))
        {
            sb.Append("command: ").Append(OneLine(command)).Append('\n');
        }
        sb.Append("description: ").Append(OneLine(description)).Append('\n');
        sb.Append("---\n\n");
        sb.Append(instructions.Replace("\r\n", "\n").Trim()).Append('\n');
        return sb.ToString();
    }

    /// <summary>The value on one line, without characters that would end the front matter.</summary>
    public static string OneLine(string? value)
    {
        var single = string.Join(' ', (value ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return single.Length > MaxDescriptionLength ? single[..MaxDescriptionLength].TrimEnd() : single;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Unquote(string value) =>
        value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\''))
            ? value[1..^1].Trim()
            : value;
}
