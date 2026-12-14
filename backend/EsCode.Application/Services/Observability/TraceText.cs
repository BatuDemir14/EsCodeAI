namespace EsCode.Application.Services.Observability;

/// <summary>
/// Caps text kept in a trace or an export. The cut never falls inside a word-like run (keys, tokens, paths): it
/// moves back to the start of that run, so a capped text cannot end in the first half of a secret. Redact the full
/// text first, then cap.
/// </summary>
public static class TraceText
{
    public const int PreviewChars = 400;
    public const int EventChars = 600;
    public const int ErrorChars = 2000;

    public static string Cap(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (text.Length <= maxChars) return text;
        int cut = maxChars;
        if (IsTokenChar(text[cut]))
        {
            while (cut > 0 && IsTokenChar(text[cut - 1])) cut--;
        }
        return string.Concat(text.AsSpan(0, cut), $"… [+{text.Length - cut} karakter]");
    }

    private static bool IsTokenChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or '+' or '/' or '=' or '.' or '~' or '%';
}
