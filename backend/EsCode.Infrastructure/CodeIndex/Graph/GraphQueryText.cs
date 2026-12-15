namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>
/// Splits a free-text graph query into tokens and their case variants. Matching is by substring, with the
/// words exactly as typed: no stemming and no translation. Besides the invariant case forms the Turkish
/// ones are tried (<c>i/İ</c>, <c>ı/I</c>), so <c>ödeme</c> finds <c>ÖdemeServisi</c> and <c>siparis</c>
/// finds <c>SİPARİS</c>.
/// </summary>
internal static class GraphQueryText
{
    public const int MaxTokens = 6;
    private const int MinTokenLength = 2;
    private const int MaxTokenLength = 80;

    private static readonly char[] Separators =
        [' ', '\t', '\r', '\n', ',', ';', '|', '/', '\\', '(', ')', '[', ']', '{', '}', '"', '\'', '`', '.', ':', '<', '>', '?', '!'];

    public static List<string> Tokens(string? text)
    {
        var tokens = new List<string>();
        foreach (var raw in (text ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = raw.Length > MaxTokenLength ? raw[..MaxTokenLength] : raw;
            if (token.Length < MinTokenLength) continue;
            if (tokens.Exists(t => Matches(t, token) && t.Length == token.Length)) continue;
            tokens.Add(token);
            if (tokens.Count == MaxTokens) break;
        }

        return tokens;
    }

    /// <summary>The spellings of a token to look for: as typed, lower, upper and capitalised, invariant and Turkish.</summary>
    public static List<string> Variants(string token)
    {
        var variants = new List<string>();
        void Add(string value)
        {
            if (value.Length > 0 && !variants.Contains(value, StringComparer.Ordinal)) variants.Add(value);
        }

        Add(token);
        foreach (bool turkish in new[] { false, true })
        {
            var lower = Lower(token, turkish);
            var upper = Upper(token, turkish);
            Add(lower);
            Add(upper);
            Add(Upper(lower[..1], turkish) + lower[1..]);
        }

        return variants;
    }

    /// <summary>True when <paramref name="text"/> contains the token in any of its case forms.</summary>
    public static bool Matches(string text, string token) => IndexOf(text, token) >= 0;

    public static int IndexOf(string text, string token)
    {
        foreach (var variant in Variants(token))
        {
            int at = text.IndexOf(variant, StringComparison.OrdinalIgnoreCase);
            if (at >= 0) return at;
        }

        return -1;
    }

    private static string Lower(string text, bool turkish) =>
        turkish ? text.Replace('I', 'ı').Replace('İ', 'i').ToLowerInvariant() : text.ToLowerInvariant();

    private static string Upper(string text, bool turkish) =>
        turkish ? text.Replace('i', 'İ').Replace('ı', 'I').ToUpperInvariant() : text.ToUpperInvariant();
}
