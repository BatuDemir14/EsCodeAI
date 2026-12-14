using System.Text;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// Prepares SQL text for <see cref="SqlStatementClassifier"/>: removes comments (<c>--</c>, <c>/* */</c>) and replaces
/// string literals, quoted identifiers and dollar-quoted bodies (<c>$$…$$</c>, <c>$tag$…$tag$</c>) with a placeholder,
/// so neither can hide or fake a statement. MySQL executable comments (<c>/*! … */</c>, <c>/*+ … */</c> hints) are kept
/// as code. <c>#</c> is never treated as a comment (in PostgreSQL it is an operator), so text after it is still judged.
/// Backslash escapes inside strings are dialect-dependent; <see cref="Strip"/> is run both ways and the caller judges
/// both results. Returns null when a quote or comment is not closed.
/// </summary>
internal static class SqlText
{
    public const string Literal = "'?'";

    public static string? Strip(string sql, bool backslashEscapes)
    {
        var sb = new StringBuilder(sql.Length);
        int i = 0;
        while (i < sql.Length)
        {
            char c = sql[i];
            char n = i + 1 < sql.Length ? sql[i + 1] : '\0';
            if (c == '-' && n == '-')
            {
                int end = sql.IndexOf('\n', i);
                i = end < 0 ? sql.Length : end;
                continue;
            }
            if (c == '/' && n == '*')
            {
                int end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return null;
                if (i + 2 < sql.Length && sql[i + 2] is '!' or '+')
                {
                    // Executable comment: keep its content (minus an optional version number) as code.
                    var inner = sql[(i + 3)..end].TrimStart("0123456789".ToCharArray());
                    var stripped = Strip(inner, backslashEscapes);
                    if (stripped is null) return null;
                    sb.Append(' ').Append(stripped).Append(' ');
                }
                else
                {
                    sb.Append(' ');
                }
                i = end + 2;
                continue;
            }
            if (c is '\'' or '"' or '`')
            {
                int end = ClosingQuote(sql, i, c, backslashEscapes && c != '`');
                if (end < 0) return null;
                sb.Append(c == '\'' ? Literal : " \"id\" ");
                i = end + 1;
                continue;
            }
            if (c == '[' && LooksLikeBracketIdentifier(sql, i))
            {
                int end = sql.IndexOf(']', i + 1);
                sb.Append(" \"id\" ");
                i = end + 1;
                continue;
            }
            if (c == '$' && DollarTag(sql, i) is { } tag)
            {
                int end = sql.IndexOf(tag, i + tag.Length, StringComparison.Ordinal);
                if (end < 0) return null;
                sb.Append(" $body$ ");
                i = end + tag.Length;
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static int ClosingQuote(string sql, int start, char quote, bool backslashEscapes)
    {
        for (int j = start + 1; j < sql.Length; j++)
        {
            if (backslashEscapes && sql[j] == '\\') { j++; continue; }
            if (sql[j] != quote) continue;
            if (j + 1 < sql.Length && sql[j + 1] == quote) { j++; continue; } // doubled quote
            return j;
        }
        return -1;
    }

    /// <summary>T-SQL <c>[name]</c>: a closing bracket before any line break.</summary>
    private static bool LooksLikeBracketIdentifier(string sql, int start)
    {
        int close = sql.IndexOf(']', start + 1);
        int newline = sql.IndexOf('\n', start + 1);
        return close > start && (newline < 0 || close < newline);
    }

    /// <summary><c>$$</c> or <c>$tag$</c> at <paramref name="i"/> (not <c>$1</c> parameters).</summary>
    private static string? DollarTag(string sql, int i)
    {
        int j = i + 1;
        while (j < sql.Length && (char.IsLetter(sql[j]) || sql[j] == '_' || (j > i + 1 && char.IsDigit(sql[j])))) j++;
        return j < sql.Length && sql[j] == '$' ? sql[i..(j + 1)] : null;
    }
}
