using System.Net;
using System.Text.RegularExpressions;

namespace EsCode.Infrastructure.Web;

/// <summary>
/// Turns an HTML page into readable plain text: scripts, styles and other non-content elements are dropped with
/// their contents, block elements become line breaks, entities are decoded and whitespace is collapsed. The
/// result is cut at a character limit with a visible note.
/// </summary>
public static class HtmlTextExtractor
{
    public const int DefaultMaxChars = 20_000;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline;

    private static readonly Regex Comments = new("<!--.*?(-->|$)", Options, RegexTimeout);
    private static readonly Regex DroppedElements = new(
        @"<(script|style|noscript|template|svg|math|iframe|object|embed|canvas|head)\b[^>]*>.*?(</\1\s*>|$)",
        Options,
        RegexTimeout);
    private static readonly Regex BlockBreaks = new(
        @"</?(p|div|br|li|ul|ol|tr|table|h[1-6]|section|article|header|footer|nav|main|aside|pre|blockquote|dd|dt|hr)\b[^>]*>",
        Options,
        RegexTimeout);
    private static readonly Regex Tags = new("<[^>]*>", Options, RegexTimeout);
    private static readonly Regex Spaces = new(@"[ \t\f\v ]+", Options, RegexTimeout);
    private static readonly Regex BlankLines = new(@"\n\s*\n+", Options, RegexTimeout);
    private static readonly Regex Title = new(@"<title\b[^>]*>(.*?)</title\s*>", Options, RegexTimeout);

    /// <summary>Readable text of an HTML document (title first when there is one).</summary>
    public static string ToText(string html, int maxChars = DefaultMaxChars)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;
        try
        {
            var title = Title.Match(html) is { Success: true } m ? Collapse(Tags.Replace(m.Groups[1].Value, " ")) : string.Empty;
            var text = Comments.Replace(html, " ");
            text = DroppedElements.Replace(text, " ");
            text = BlockBreaks.Replace(text, "\n");
            text = Tags.Replace(text, " ");
            text = Collapse(text);
            if (title.Length > 0 && !text.StartsWith(title, StringComparison.Ordinal))
            {
                text = $"{title}\n\n{text}";
            }
            return Truncate(text, maxChars);
        }
        catch (RegexMatchTimeoutException)
        {
            return Truncate(Collapse(WebUtility.HtmlDecode(html)), maxChars);
        }
    }

    /// <summary>Normalises plain text (no HTML parsing) and cuts it at the limit.</summary>
    public static string NormalizePlainText(string text, int maxChars = DefaultMaxChars) =>
        Truncate(BlankLines.Replace(Spaces.Replace(text.Replace("\r\n", "\n").Replace('\r', '\n'), " "), "\n\n").Trim(), maxChars);

    /// <summary>Strips tags from a short HTML fragment (a search snippet) and collapses it to one line.</summary>
    public static string StripInline(string? fragment, int maxChars)
    {
        if (string.IsNullOrEmpty(fragment)) return string.Empty;
        string text;
        try
        {
            text = Tags.Replace(fragment, " ");
        }
        catch (RegexMatchTimeoutException)
        {
            text = fragment;
        }
        text = WebUtility.HtmlDecode(text);
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= maxChars ? text : text[..maxChars] + "…";
    }

    public static string Truncate(string text, int maxChars)
    {
        if (text.Length <= maxChars) return text;
        return text[..maxChars] + $"\n... (truncated: {text.Length - maxChars} more characters not shown)";
    }

    private static string Collapse(string text)
    {
        text = WebUtility.HtmlDecode(text).Replace("\r\n", "\n").Replace('\r', '\n');
        text = Spaces.Replace(text, " ");
        text = string.Join('\n', text.Split('\n').Select(l => l.Trim()));
        return BlankLines.Replace(text, "\n\n").Trim();
    }
}
