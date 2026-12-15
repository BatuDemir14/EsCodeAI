using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Agent.Compaction;

/// <summary>
/// Wraps text that came from the conversation (and so, indirectly, from files, tool output or web pages) in a
/// named tag, so a prompt can refer to it as data. The text cannot close the tag itself: any opening or closing
/// form of the tag inside it is defused first.
/// </summary>
public static class PromptDataBlock
{
    public static string Wrap(string tag, string text) => $"<{tag}>\n{Neutralize(text, tag)}\n</{tag}>";

    /// <summary>Replaces the leading <c>&lt;</c> of every opening or closing form of the given tags by <c>&amp;lt;</c>.</summary>
    public static string Neutralize(string text, params string[] tags)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        foreach (var tag in tags)
        {
            text = Regex.Replace(
                text,
                $@"<(\s*/?\s*{Regex.Escape(tag)})",
                "&lt;$1",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1));
        }
        return text;
    }
}
