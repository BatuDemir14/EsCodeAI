using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// The database policy of issue #52 for visible SQL. Each statement (split on <c>;</c> after comments and literals are
/// removed, see <see cref="SqlText"/>) falls into one class; the strictest class of all statements decides:
/// <list type="bullet">
/// <item><b>forbidden</b> (<c>sql-forbidden</c>): <c>DELETE</c>, <c>DROP</c>, <c>TRUNCATE</c>, <c>ALTER</c> (except
/// functions/procedures, unsure), <c>RENAME</c>, <c>GRANT</c>, <c>REVOKE</c>, <c>CREATE USER/ROLE/LOGIN</c> — anywhere in
/// the statement (so a writable CTE or a second batch cannot hide one; <c>ON DELETE</c> is not a statement);</item>
/// <item><b>unbounded write</b> (<c>sql-unbounded-write</c>): <c>UPDATE</c> without <c>WHERE</c> or with a trivially true one;</item>
/// <item><b>unsure</b>: procedures (<c>CALL</c>/<c>EXEC</c>), <c>DO</c> blocks, dynamic SQL, <c>CREATE</c>, <c>COPY</c>,
/// <c>SELECT … INTO</c>, <c>FOR UPDATE</c>, <c>EXPLAIN ANALYZE</c> of anything but a read, functions not on the known list,
/// <c>REPLACE</c>, <c>INSERT OVERWRITE</c>, anything unrecognised;</item>
/// <item><b>write</b> (<c>sql-write</c>): <c>UPDATE … WHERE</c>, <c>INSERT</c>, <c>MERGE</c>, <c>UPSERT</c>, <c>INSERT … ON CONFLICT</c>;</item>
/// <item><b>safe</b>: <c>SELECT</c>/<c>WITH … SELECT</c>/<c>SHOW</c>/<c>DESCRIBE</c>/<c>EXPLAIN</c>, transaction control.</item>
/// </list>
/// </summary>
internal static class SqlStatementClassifier
{
    private static readonly Regex Token = new(@"[A-Za-z_][A-Za-z0-9_$]*|'\?'|\S", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> AlwaysForbidden = new(StringComparer.Ordinal) { "DROP", "TRUNCATE", "RENAME", "GRANT", "REVOKE" };

    private static readonly HashSet<string> ReadStarts = new(StringComparer.Ordinal) { "SELECT", "WITH", "VALUES", "TABLE", "SHOW", "DESCRIBE", "DESC", "EXPLAIN", "USE", "GO" };

    private static readonly HashSet<string> TransactionControl = new(StringComparer.Ordinal)
    {
        "BEGIN", "START", "COMMIT", "ROLLBACK", "END", "SAVEPOINT", "RELEASE", "ABORT"
    };

    private static readonly HashSet<string> KnownFunctions = new(StringComparer.Ordinal)
    {
        "COUNT", "SUM", "AVG", "MIN", "MAX", "NOW", "COALESCE", "LOWER", "UPPER", "LENGTH", "LEN", "CHAR_LENGTH", "SUBSTRING",
        "SUBSTR", "TRIM", "LTRIM", "RTRIM", "ROUND", "FLOOR", "CEIL", "CEILING", "ABS", "CAST", "CONVERT", "CONCAT", "CONCAT_WS",
        "DATE", "DATE_TRUNC", "DATE_PART", "EXTRACT", "IFNULL", "ISNULL", "NULLIF", "GREATEST", "LEAST", "TO_CHAR", "TO_DATE",
        "TO_TIMESTAMP", "ROW_NUMBER", "RANK", "DENSE_RANK", "LAG", "LEAD", "STRING_AGG", "ARRAY_AGG", "GROUP_CONCAT",
        "JSON_EXTRACT", "JSON_AGG", "JSONB_AGG", "JSON_BUILD_OBJECT", "JSON_OBJECT", "REPLACE", "POSITION", "LEFT", "RIGHT",
        "MOD", "POWER", "SQRT", "DATEADD", "DATEDIFF", "GETDATE", "GETUTCDATE", "SYSDATETIME", "YEAR", "MONTH", "DAY", "HOUR",
        "MINUTE", "SECOND", "FORMAT", "STRFTIME", "DATETIME", "JULIANDAY", "TYPEOF", "COUNT_BIG", "STDDEV", "VARIANCE",
        "FIRST_VALUE", "LAST_VALUE", "NTILE", "UNNEST", "VERSION", "IIF", "DECODE", "NVL", "ANY_VALUE", "BOOL_AND", "BOOL_OR"
    };

    private static readonly HashSet<string> ParenKeywords = new(StringComparer.Ordinal)
    {
        "IN", "EXISTS", "VALUES", "AS", "ON", "USING", "FROM", "JOIN", "AND", "OR", "NOT", "WHERE", "SELECT", "OVER", "FILTER",
        "WITHIN", "CASE", "WHEN", "THEN", "ELSE", "ANY", "ALL", "SOME", "INTO", "TOP", "LIMIT", "HAVING", "BY", "UNION",
        "INTERSECT", "EXCEPT", "WITH", "LATERAL", "TABLE", "ROW", "ARRAY", "IS", "NULL", "SET", "RETURNING", "DISTINCT",
        "INTERVAL", "COUNT", "MATERIALIZED", "RECURSIVE", "OFFSET", "FETCH", "WINDOW", "PARTITION", "ORDER", "GROUP", "BETWEEN", "LIKE",
        "CONFLICT", "KEY", "PRIMARY", "REFERENCES", "UNIQUE", "CHECK", "CONSTRAINT", "OUTPUT", "MATCHED", "USING"
    };

    /// <summary>Every combination of backslash escapes, <c>--</c> comments and <c>#</c> comments.</summary>
    private static readonly (bool Escapes, bool Dash, bool Hash)[] Readings =
        [.. from e in new[] { false, true } from d in new[] { true, false } from h in new[] { false, true } select (e, d, h)];

    /// <summary>Judges the SQL; records what it finds in <paramref name="state"/>.</summary>
    public static void Classify(string sql, string raw, WalkState state)
    {
        // Every plausible reading (comment rules and string escapes differ between databases): the strictest wins.
        foreach (var (escapes, dash, hash) in Readings)
        {
            var stripped = SqlText.Strip(sql, escapes, dash, hash);
            if (stripped is null)
            {
                state.Unsure("SQL içinde kapanmamış tırnak veya yorum var", raw);
                // Deny direction: judge the raw text as one reading too, so an unclosed quote cannot hide a statement.
                stripped = sql;
            }
            foreach (var statement in stripped.Split(';').Select(s => s.Trim()).Where(s => s.Length > 0))
            {
                ClassifyStatement(statement, state);
            }
        }
    }

    private static void ClassifyStatement(string statement, WalkState state)
    {
        var tokens = Token.Matches(statement).Select(m => m.Value).ToList();
        var words = tokens.Select(t => t.ToUpperInvariant()).ToList();
        var shown = DestructiveCommandClassifier.Shorten(statement);
        if (words.Count == 0) return;

        if (ForbiddenKeyword(words) is { } forbidden)
        {
            state.Findings.Add(DestructiveFindings.SqlForbidden, $"{forbidden}: {shown}");
            return;
        }

        var first = words[0];
        if (TransactionControl.Contains(first) || (first == "SET" && words.ElementAtOrDefault(1) == "TRANSACTION")) return;

        if (ReadStarts.Contains(first))
        {
            if (first == "EXPLAIN" && words.Skip(1).Take(3).Any(w => w is "ANALYZE" or "ANALYSE"))
            {
                int start = words.FindIndex(1, w => w is "SELECT" or "WITH" or "UPDATE" or "INSERT" or "MERGE" or "DELETE" or "VALUES");
                if (start < 0 || words[start] is not ("SELECT" or "WITH" or "VALUES") || ReadProblem(words, tokens) is not null)
                {
                    state.Unsure("EXPLAIN ANALYZE sorguyu gerçekten çalıştırır", shown);
                }
                return;
            }
            if (ReadProblem(words, tokens) is { } problem) state.Unsure(problem, shown);
            return;
        }

        switch (first)
        {
            case "UPDATE":
                if (UnknownFunction(words, tokens) is { } fn) { state.Unsure($"Bilinmeyen fonksiyon {fn}()", shown); return; }
                state.Findings.Add(IsUnbounded(words, tokens) ? DestructiveFindings.SqlUnbounded : DestructiveFindings.SqlWrite, DescribeUpdate(words, tokens, shown));
                return;
            case "INSERT" or "MERGE" or "UPSERT":
                if (words.Contains("OVERWRITE")) { state.Unsure("INSERT OVERWRITE tablonun içeriğini değiştirir", shown); return; }
                if (UnknownFunction(words, tokens) is { } f) { state.Unsure($"Bilinmeyen fonksiyon {f}()", shown); return; }
                state.Findings.Add(DestructiveFindings.SqlWrite, $"{first}: {shown}");
                return;
        }

        state.Unsure($"'{first}' deyimi değerlendirilemiyor (yordam, dinamik SQL, şema değişikliği olabilir)", shown);
    }

    private static string? ForbiddenKeyword(List<string> words)
    {
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            var prev = i > 0 ? words[i - 1] : string.Empty;
            var next = i + 1 < words.Count ? words[i + 1] : string.Empty;
            if (AlwaysForbidden.Contains(w)) return w;
            if (w == "DELETE" && prev != "ON") return w;
            if (w == "ALTER" && next is not ("FUNCTION" or "PROCEDURE")) return w;
            if (w == "CREATE")
            {
                int k = i + 1;
                if (k < words.Count && words[k] == "OR" && k + 1 < words.Count && words[k + 1] == "REPLACE") k += 2;
                if (k < words.Count && words[k] is "USER" or "ROLE" or "LOGIN") return $"CREATE {words[k]}";
            }
        }
        return null;
    }

    /// <summary>Why a read-looking statement is not a plain read, or null.</summary>
    private static string? ReadProblem(List<string> words, List<string> tokens)
    {
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            var prev = i > 0 ? words[i - 1] : string.Empty;
            if (w is "INTO" or "OUTFILE" or "DUMPFILE") return "SELECT … INTO bir tabloya/dosyaya yazar";
            if (w == "FOR" && i + 1 < words.Count && words[i + 1] is "UPDATE" or "SHARE" or "NO" or "KEY") return "FOR UPDATE satırları kilitler";
            if (w is "UPDATE" or "INSERT" or "MERGE" or "UPSERT" && prev is not ("ON" or "FOR")) return "Okuma sorgusu içinde veri değişikliği";
            if (w is "CALL" or "EXEC" or "EXECUTE" or "DO" or "COPY" or "CREATE" or "SET" or "LOCK") return $"Okuma sorgusu içinde {w}";
        }
        return UnknownFunction(words, tokens) is { } fn ? $"Bilinmeyen fonksiyon {fn}(): ne yaptığı bilinmiyor" : null;
    }

    private static string? UnknownFunction(List<string> words, List<string> tokens)
    {
        for (int i = 0; i + 1 < words.Count; i++)
        {
            if (words[i + 1] != "(" || !char.IsLetter(words[i][0]) && words[i][0] != '_') continue;
            var prev = i > 0 ? words[i - 1] : string.Empty;
            if (KnownFunctions.Contains(words[i]) || ParenKeywords.Contains(words[i]) || prev is "INTO" or "TABLE" or "UPDATE" or "JOIN" or "FROM") continue;
            return tokens[i];
        }
        return null;
    }

    private static int IndexAtDepthZero(List<string> words, string keyword, int from)
    {
        int depth = 0;
        for (int i = from; i < words.Count; i++)
        {
            if (words[i] == "(") depth++;
            else if (words[i] == ")") depth--;
            else if (depth == 0 && words[i] == keyword) return i;
        }
        return -1;
    }

    private static bool IsUnbounded(List<string> words, List<string> tokens)
    {
        int where = IndexAtDepthZero(words, "WHERE", 1);
        if (where < 0) return true;
        var condition = words.Skip(where + 1).TakeWhile(w => w is not ("RETURNING" or "ORDER" or "LIMIT" or "OUTPUT")).ToList();
        var joined = string.Concat(condition);
        if (condition.Count == 0 || joined is "TRUE" or "1" or "NOTFALSE" or "'?'='?'" or "1<>0" or "1!=0") return true;
        // "a = a" for the same literal or column ("1=1", "id=id").
        return condition.Count == 3 && condition[1] == "=" && condition[0] == condition[2];
    }

    private static string DescribeUpdate(List<string> words, List<string> tokens, string shown)
    {
        int set = IndexAtDepthZero(words, "SET", 1);
        int where = IndexAtDepthZero(words, "WHERE", 1);
        var table = set > 1 ? string.Join(' ', tokens.Skip(1).Take(set - 1).Where(t => t.ToUpperInvariant() is not ("ONLY" or "LOW_PRIORITY" or "IGNORE"))) : "?";
        var columns = new List<string>();
        int end = where < 0 ? words.Count : where;
        for (int i = set + 1; set >= 0 && i + 1 < end; i++)
        {
            if (words[i + 1] == "=" && (i == set + 1 || words[i - 1] == ",")) columns.Add(tokens[i]);
        }
        var condition = where < 0 ? "YOK (tüm satırlar)" : string.Join(' ', tokens.Skip(where + 1));
        return $"UPDATE tablo: {table}; sütunlar: {string.Join(", ", columns)}; koşul (WHERE): {condition} — {shown}";
    }
}
