using System.Text;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// A careful line-based reader for the subset of TOML that <c>pyproject.toml</c> and <c>Cargo.toml</c> use: table
/// headers (<c>[a.b]</c>, <c>[[a]]</c>), <c>key = value</c> lines (dotted keys resolved), comments and arrays spanning
/// several lines. It returns every key with its effective table and raw value. It fails closed (returns null, so the
/// scope guard treats the file as protected): multi-line strings, any backslash escape, unbalanced brackets, a
/// duplicate key, an inline table outside a dependency table, or any line it does not recognise.
/// </summary>
internal static class TomlLineReader
{
    /// <summary>One key: its table (dotted, without brackets), its key (quotes removed) and its raw value.</summary>
    public sealed record Entry(string Table, string Key, string Value);

    public static List<Entry>? Read(string text)
    {
        var entries = new List<Entry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var table = string.Empty;
        string? pendingKey = null;
        var pendingValue = new StringBuilder();

        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            // Fail closed: multi-line strings and escapes are where a line reader can be fooled.
            if (rawLine.Contains("\"\"\"", StringComparison.Ordinal) || rawLine.Contains("'''", StringComparison.Ordinal) || rawLine.Contains('\\'))
            {
                return null;
            }

            var line = StripComment(rawLine).Trim();
            if (pendingKey is not null)
            {
                pendingValue.Append(' ').Append(line);
                int b = Balance(pendingValue.ToString());
                if (b < 0) return null;
                if (b == 0)
                {
                    if (!Add(entries, seen, table, pendingKey, pendingValue.ToString().Trim())) return null;
                    pendingKey = null;
                    pendingValue.Clear();
                }
                continue;
            }

            if (line.Length == 0) continue;
            if (line.StartsWith('['))
            {
                if (!line.EndsWith(']') || Balance(line) != 0) return null;
                table = Unquote(line.Trim('[', ']').Trim());
                if (table.Length == 0) return null;
                continue;
            }

            int eq = IndexOutsideQuotes(line, '=');
            if (eq <= 0) return null;
            var key = Unquote(line[..eq].Trim());
            var value = line[(eq + 1)..].Trim();
            if (key.Length == 0 || value.Length == 0) return null;

            int balance = Balance(value);
            if (balance < 0) return null;
            if (value.StartsWith('{') && !IsDependencyTable(Combine(table, key))) return null; // an inline table could hide [package] fields
            if (balance > 0)
            {
                if (value.StartsWith('{')) return null; // multi-line inline tables are not TOML 1.0
                pendingKey = key;
                pendingValue.Append(value);
                continue;
            }
            if (!Add(entries, seen, table, key, value)) return null;
        }

        return pendingKey is null ? entries : null;
    }

    /// <summary>Records a key under its effective table (dotted keys such as <c>package.version = …</c> resolved); false for a duplicate.</summary>
    private static bool Add(List<Entry> entries, HashSet<string> seen, string table, string key, string value)
    {
        var full = Combine(table, key);
        int dot = full.LastIndexOf('.');
        var effectiveTable = dot < 0 ? string.Empty : full[..dot];
        var effectiveKey = dot < 0 ? full : full[(dot + 1)..];
        if (!seen.Add(full)) return false;
        entries.Add(new Entry(effectiveTable, effectiveKey, value));
        return true;
    }

    private static string Combine(string table, string key) => table.Length == 0 ? key : $"{table}.{key}";

    /// <summary>An inline table is only accepted as a dependency specification (<c>serde = { version = "1" }</c>).</summary>
    private static bool IsDependencyTable(string fullKey)
    {
        var segments = fullKey.Split('.');
        return segments.Length >= 2 && segments[^2] is "dependencies" or "dev-dependencies" or "build-dependencies" or "optional-dependencies";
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
