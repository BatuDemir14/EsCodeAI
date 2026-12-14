using System.Text;

namespace EsCode.Benchmarks.Reporting;

/// <summary>
/// Report text comes from the model and from code the agent wrote (notes, error text, file names, tool
/// names, model ids): it is untrusted. Nothing of it may become Markdown structure, a link, an image or HTML.
/// </summary>
public static class MarkdownEscaper
{
    private const string EscapedCharacters = "\\`*_[]!|";

    /// <summary>For table cells, list items and headings: one line, every structural character escaped.</summary>
    public static string Inline(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            if (c is '\r' or '\n' or '\t' or '\u2028' or '\u2029' or '\u0085' or '\v' or '\f')
            {
                sb.Append(' ');
            }
            else if (c is '&' or '<' or '>')
            {
                // Entities, not backslashes: no renderer may see a tag here.
                sb.Append(c == '&' ? "&amp;" : c == '<' ? "&lt;" : "&gt;");
            }
            else if (char.IsControl(c))
            {
                // Dropped.
            }
            else
            {
                if (EscapedCharacters.Contains(c))
                {
                    sb.Append('\\');
                }
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// A code span for a single-line value such as a file name: line breaks become spaces and the delimiter
    /// is one backtick longer than the longest backtick run inside.
    /// </summary>
    public static string CodeSpan(string? text)
    {
        var line = OneLine(text);
        if (line.Length == 0)
        {
            return "` `";
        }

        var fence = new string('`', LongestBacktickRun(line) + 1);
        // Padding keeps a value that starts or ends with a backtick apart from the delimiter.
        return string.Concat(fence, " ", line, " ", fence);
    }

    /// <summary>A fenced block whose fence is longer than every backtick run in the text (at least three).</summary>
    public static string FencedBlock(string? text)
    {
        var body = (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimEnd('\n');
        var fence = new string('`', Math.Max(3, LongestBacktickRun(body) + 1));
        return string.Concat(fence, "text\n", body, "\n", fence, "\n");
    }

    private static string OneLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\r' or '\n' or '\t' or '\u2028' or '\u2029' or '\u0085' || char.IsControl(c))
            {
                sb.Append(' ');
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString().Trim();
    }

    private static int LongestBacktickRun(string text)
    {
        int longest = 0;
        int current = 0;
        foreach (var c in text)
        {
            current = c == '`' ? current + 1 : 0;
            longest = Math.Max(longest, current);
        }
        return longest;
    }
}
