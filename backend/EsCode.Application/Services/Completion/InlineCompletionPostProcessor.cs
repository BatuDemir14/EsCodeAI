using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Completion;

/// <summary>
/// Turns a raw model answer into text that can be inserted at the cursor: drops code fences and explanation
/// lines, removes an echo of the code before the cursor and the tail that repeats the code after it, and caps
/// the length. Returns an empty string when nothing insertable is left.
/// </summary>
public static partial class InlineCompletionPostProcessor
{
    private const int MaxEchoLines = 30;
    private const int MaxSuffixLinesCompared = 20;
    private const string ClosingCharacters = ")]}>;,'\"`";

    [GeneratedRegex(
        @"^\s*(here('s| is| are)\b|sure\b|certainly\b|of course\b|okay\b|ok,|the (completed|completion|missing|inserted|code to insert)\b|completion:|output:|insert(ion)?:|explanation:|note:|i('ve| have| will| would)\b|this (code|completion|snippet|will|adds|completes|implements)\b)",
        RegexOptions.IgnoreCase)]
    private static partial Regex ExplanationLine();

    public static string Clean(string? raw, string prefix, string suffix)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        var text = raw.Replace("\r\n", "\n");
        text = StripCodeFence(text);
        text = text.Replace(InlineCompletionPromptBuilder.CursorMarker, string.Empty, StringComparison.Ordinal);
        text = DropExplanationLines(text);
        text = StripEchoedPrefix(text, prefix.Replace("\r\n", "\n"));
        text = TrimSuffixOverlap(text.TrimEnd(), suffix.Replace("\r\n", "\n"));
        text = Cap(text).TrimEnd();
        return string.IsNullOrWhiteSpace(text) ? string.Empty : text;
    }

    /// <summary>When the answer contains a fenced block, only its body is kept; prose around it is explanation.</summary>
    internal static string StripCodeFence(string text)
    {
        int open = text.IndexOf("```", StringComparison.Ordinal);
        if (open < 0) return text;

        int bodyStart = text.IndexOf('\n', open);
        if (bodyStart < 0) return string.Empty; // a lone fence line ("```ts") carries no code
        bodyStart++;

        int close = text.IndexOf("```", bodyStart, StringComparison.Ordinal);
        var body = close < 0 ? text[bodyStart..] : text[bodyStart..close];
        return body.EndsWith('\n') ? body[..^1] : body;
    }

    /// <summary>Removes chatty lines ("Here is the completion:", "This code adds ...") at the start and the end.</summary>
    internal static string DropExplanationLines(string text)
    {
        var lines = text.Split('\n').ToList();
        while (lines.Count > 0 && (ExplanationLine().IsMatch(lines[0]) || (lines.Count > 1 && lines[0].Length == 0 && ExplanationLine().IsMatch(lines[1]))))
        {
            lines.RemoveAt(0);
        }
        while (lines.Count > 0 && (ExplanationLine().IsMatch(lines[^1]) || lines[^1].Trim().Length == 0 && lines.Count > 1 && ExplanationLine().IsMatch(lines[^2])))
        {
            lines.RemoveAt(lines.Count - 1);
        }
        return string.Join('\n', lines);
    }

    /// <summary>Drops the start of the answer when it repeats the end of the text before the cursor.</summary>
    internal static string StripEchoedPrefix(string text, string prefix)
    {
        if (prefix.Length == 0 || text.Length == 0) return text;

        var lines = prefix.Split('\n');
        for (int n = Math.Min(lines.Length, MaxEchoLines); n >= 1; n--)
        {
            var tail = string.Join('\n', lines[^n..]);
            if (tail.Trim().Length < 2) continue;
            if (text.StartsWith(tail, StringComparison.Ordinal)) return text[tail.Length..];
        }

        // The cursor line repeated with different indentation ("  return" answered as "return x;").
        var cursorLine = lines[^1].TrimStart();
        if (cursorLine.Trim().Length >= 2)
        {
            var trimmed = text.TrimStart(' ', '\t');
            if (trimmed.StartsWith(cursorLine, StringComparison.Ordinal)) return trimmed[cursorLine.Length..];
        }
        return text;
    }

    /// <summary>
    /// Cuts the end of the answer that repeats the code right after the cursor: whole lines (compared without
    /// surrounding whitespace, e.g. a closing brace that is already there) and then the rest of the cursor line
    /// (e.g. a closing parenthesis).
    /// </summary>
    internal static string TrimSuffixOverlap(string text, string suffix)
    {
        if (suffix.Length == 0 || text.Length == 0) return text;

        int firstBreak = suffix.IndexOf('\n');
        var restOfLine = firstBreak < 0 ? suffix : suffix[..firstBreak];
        var following = new List<string>();
        if (restOfLine.Trim().Length > 0) following.Add(restOfLine.Trim());
        if (firstBreak >= 0)
        {
            following.AddRange(suffix[(firstBreak + 1)..].Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .Take(MaxSuffixLinesCompared));
        }

        var lines = text.Split('\n');
        for (int m = Math.Min(lines.Length, following.Count); m >= 1; m--)
        {
            bool repeats = true;
            for (int i = 0; i < m && repeats; i++)
            {
                repeats = string.Equals(lines[lines.Length - m + i].Trim(), following[i], StringComparison.Ordinal);
            }
            if (repeats)
            {
                text = string.Join('\n', lines[..^m]).TrimEnd();
                break;
            }
        }

        // A one-character overlap only counts for closing punctuation: "(a" + "a)" may well be intended.
        var rest = restOfLine.TrimEnd();
        for (int k = Math.Min(rest.Length, text.Length); k >= 1; k--)
        {
            if (k == 1 && !ClosingCharacters.Contains(rest[0])) break;
            if (text.EndsWith(rest[..k], StringComparison.Ordinal))
            {
                return text[..^k];
            }
        }
        return text;
    }

    /// <summary>At most <see cref="InlineCompletionLimits.MaxCompletionLines"/> lines and <see cref="InlineCompletionLimits.MaxCompletionChars"/> characters, cut at a line end when possible.</summary>
    internal static string Cap(string text)
    {
        var lines = text.Split('\n');
        if (lines.Length > InlineCompletionLimits.MaxCompletionLines)
        {
            text = string.Join('\n', lines[..InlineCompletionLimits.MaxCompletionLines]);
        }
        if (text.Length <= InlineCompletionLimits.MaxCompletionChars) return text;

        var cut = text[..InlineCompletionLimits.MaxCompletionChars];
        int lastBreak = cut.LastIndexOf('\n');
        return lastBreak > 0 ? cut[..lastBreak] : cut;
    }
}
