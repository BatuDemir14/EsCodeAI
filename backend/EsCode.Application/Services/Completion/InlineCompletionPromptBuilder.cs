using System.Text;
using EsCode.Application.Models;

namespace EsCode.Application.Services.Completion;

/// <summary>
/// Builds the chat prompt of an inline completion: the file around the cursor with a <see cref="CursorMarker"/>,
/// and a system instruction that asks for the inserted text only (no explanation, no code fence).
/// </summary>
public static class InlineCompletionPromptBuilder
{
    public const string CursorMarker = "<CURSOR>";

    public const string SystemPrompt = """
You are the inline code completion engine of a code editor.
You receive part of a file in which <CURSOR> marks the caret position.
Reply with ONLY the exact text to insert at <CURSOR> so that the code is correct and complete there.
Rules:
- No explanation, no comments about the answer, no markdown, no code fences.
- Do not repeat any text that comes before or after <CURSOR>; continue exactly where the cursor is.
- Keep the indentation style of the file. Prefer completing the current statement or block.
- If nothing useful should be inserted, reply with an empty message.
""";

    /// <summary>The last <see cref="InlineCompletionLimits.PrefixLines"/> lines of the text before the cursor, character-capped.</summary>
    public static string TrimPrefix(string prefix)
    {
        var text = Normalize(prefix);
        var cut = IndexAfterLastLines(text, InlineCompletionLimits.PrefixLines);
        text = text[cut..];
        return text.Length > InlineCompletionLimits.MaxPrefixChars
            ? text[^InlineCompletionLimits.MaxPrefixChars..]
            : text;
    }

    /// <summary>The first <see cref="InlineCompletionLimits.SuffixLines"/> lines of the text after the cursor, character-capped.</summary>
    public static string TrimSuffix(string suffix)
    {
        var text = Normalize(suffix);
        var end = IndexBeforeFirstLines(text, InlineCompletionLimits.SuffixLines);
        text = text[..end];
        return text.Length > InlineCompletionLimits.MaxSuffixChars
            ? text[..InlineCompletionLimits.MaxSuffixChars]
            : text;
    }

    /// <param name="prefix">Already trimmed with <see cref="TrimPrefix"/>.</param>
    /// <param name="suffix">Already trimmed with <see cref="TrimSuffix"/>.</param>
    /// <param name="snippets">Context excerpts that passed the path policy.</param>
    public static List<LlmChatMessage> Build(
        string filePath,
        string? language,
        string prefix,
        string suffix,
        IReadOnlyList<InlineCompletionSnippet> snippets)
    {
        var user = new StringBuilder();
        user.Append("File: ").Append(filePath).Append('\n');
        if (!string.IsNullOrWhiteSpace(language))
        {
            user.Append("Language: ").Append(language).Append('\n');
        }

        if (snippets.Count > 0)
        {
            user.Append("\nOther open files (context only, do not complete them):\n");
            foreach (var snippet in snippets)
            {
                user.Append("--- ").Append(snippet.FilePath).Append(" ---\n")
                    .Append(snippet.Content).Append('\n');
            }
        }

        user.Append("\nComplete the code at ").Append(CursorMarker).Append(":\n<file>\n")
            .Append(prefix).Append(CursorMarker).Append(suffix)
            .Append("\n</file>");

        return
        [
            new LlmChatMessage("system", SystemPrompt),
            new LlmChatMessage("user", user.ToString())
        ];
    }

    /// <summary>Excerpts of other tabs that may be sent: not blocked, not binary, not the file itself, capped.</summary>
    public static List<InlineCompletionSnippet> SelectSnippets(
        string filePath,
        IEnumerable<InlineCompletionSnippet>? snippets,
        IReadOnlyCollection<string> ignoredDirectories)
    {
        if (snippets is null) return [];
        return snippets
            .Where(s => !string.IsNullOrWhiteSpace(s.Content) &&
                        !string.Equals(s.FilePath, filePath, StringComparison.Ordinal) &&
                        !InlineCompletionPathPolicy.IsBlocked(s.FilePath, ignoredDirectories) &&
                        !InlineCompletionPathPolicy.LooksBinary(s.Content))
            .Take(InlineCompletionLimits.MaxSnippets)
            .Select(s => new InlineCompletionSnippet(
                s.FilePath,
                s.Content.Length > InlineCompletionLimits.MaxSnippetChars
                    ? Normalize(s.Content[..InlineCompletionLimits.MaxSnippetChars])
                    : Normalize(s.Content)))
            .ToList();
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n");

    /// <summary>Start index of the last <paramref name="lines"/> lines (0 when the text has fewer).</summary>
    private static int IndexAfterLastLines(string text, int lines)
    {
        int seen = 0;
        for (int i = text.Length - 1; i >= 0; i--)
        {
            if (text[i] == '\n' && ++seen == lines) return i + 1;
        }
        return 0;
    }

    /// <summary>End index (exclusive) of the first <paramref name="lines"/> lines.</summary>
    private static int IndexBeforeFirstLines(string text, int lines)
    {
        int seen = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n' && ++seen == lines) return i;
        }
        return text.Length;
    }
}
