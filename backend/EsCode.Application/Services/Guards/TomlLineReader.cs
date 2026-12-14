using System.Text;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// A careful line-based reader for the subset of TOML that <c>pyproject.toml</c> and <c>Cargo.toml</c> use: table
/// headers (<c>[a.b]</c>, <c>[[a]]</c>), <c>key = value</c> lines, comments, arrays spanning several lines and
/// multi-line strings. It returns every key with its table and raw value. Anything it does not recognise (a
/// multi-line inline table, a stray line) makes it give up and return null, so the scope guard treats the file as
/// protected instead of guessing.
/// </summary>
internal static class TomlLineReader
{
    /// <summary>One key: its table (dotted, without brackets), its key (quotes removed) and its raw value.</summary>
    public sealed record Entry(string Table, string Key, string Value);

    public static List<Entry>? Read(string text)
    {
        var entries = new List<Entry>();
        var table = string.Empty;
        string? pendingKey = null;
        var pendingValue = new StringBuilder();
        string? stringFence = null;

        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (stringFence is not null)
            {
                if (rawLine.Contains(stringFence, StringComparison.Ordinal)) stringFence = null;
                continue;
            }

            var line = StripComment(rawLine).Trim();
            if (pendingKey is not null)
            {
                pendingValue.Append(' ').Append(line);
                if (Balance(pendingValue.ToString()) == 0)
                {
                    entries.Add(new Entry(table, pendingKey, pendingValue.ToString().Trim()));
                    pendingKey = null;
                    pendingValue.Clear();
                }
                continue;
            }

            if (line.Length == 0) continue;
            if (line.StartsWith('['))
            {
                if (!line.EndsWith(']')) return null;
                table = Unquote(line.Trim('[', ']').Trim());
                continue;
            }

            int eq = IndexOutsideQuotes(line, '=');
            if (eq <= 0) return null;
            var key = Unquote(line[..eq].Trim());
            var value = line[(eq + 1)..].Trim();

            if (value.StartsWith("\"\"\"", StringComparison.Ordinal) || value.StartsWith("'''", StringComparison.Ordinal))
            {
                var fence = value[..3];
                if (value.Length < 6 || !value[3..].Contains(fence, StringComparison.Ordinal)) stringFence = fence;
                entries.Add(new Entry(table, key, value));
                continue;
            }

            int balance = Balance(value);
            if (balance < 0) return null;
            if (balance > 0)
            {
                if (value.StartsWith('{')) return null; // multi-line inline tables are not TOML 1.0
                pendingKey = key;
                pendingValue.Append(value);
                continue;
            }
            entries.Add(new Entry(table, key, value));
        }

        return pendingKey is null && stringFence is null ? entries : null;
    }

    /// <summary>The quoted strings of an array value (<c>["a>=1", 'b']</c> → <c>a&gt;=1</c>, <c>b</c>).</summary>
    public static IEnumerable<string> ArrayStrings(string value)
    {
        int i = 0;
        while (i < value.Length)
        {
            char c = value[i];
            if (c is '"' or '\'')
            {
                int close = value.IndexOf(c, i + 1);
                if (close < 0) yield break;
                yield return value[(i + 1)..close];
                i = close + 1;
                continue;
            }
            i++;
        }
    }

    /// <summary>The package name of a requirement such as <c>requests[socks]&gt;=2.0; python_version&gt;"3"</c>.</summary>
    public static string RequirementName(string requirement)
    {
        int end = requirement.IndexOfAny(['<', '>', '=', '!', '~', '[', ';', '(', '@', ' ']);
        return (end < 0 ? requirement : requirement[..end]).Trim().ToLowerInvariant();
    }

    private static string StripComment(string line)
    {
        int hash = IndexOutsideQuotes(line, '#');
        return hash < 0 ? line : line[..hash];
    }

    private static int IndexOutsideQuotes(string line, char target)
    {
        char quote = '\0';
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quote != '\0')
            {
                if (c == '\\' && quote == '"') { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'') quote = c;
            else if (c == target) return i;
        }
        return -1;
    }

    private static int Balance(string value)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (quote != '\0')
            {
                if (c == '\\' && quote == '"') { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'') quote = c;
            else if (c is '[' or '{') depth++;
            else if (c is ']' or '}') depth--;
        }
        return depth;
    }

    private static string Unquote(string key) => key.Replace("\"", string.Empty).Replace("'", string.Empty).Trim();
}
