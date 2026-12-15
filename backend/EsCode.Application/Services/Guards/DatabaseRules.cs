namespace EsCode.Application.Services.Guards;

/// <summary>
/// Database clients and data tools (issue #52). The SQL (or Mongo/Redis command) is found where the client takes it:
/// an inline option (<c>psql -c</c>, <c>mysql -e</c>, <c>sqlcmd -Q/-q</c>, <c>sqlite3 db "…"</c>, <c>mongosh --eval</c>,
/// <c>redis-cli CMD</c> …), a script file inside the workspace (<c>-f</c>, <c>-i</c>, <c>&lt; file.sql</c>), or stdin that is
/// visible (here-document, here-string, <c>echo … |</c>). It is then judged by <see cref="SqlStatementClassifier"/> or
/// <see cref="NoSqlCommandRules"/>. A client with no visible input (interactive, a file outside the workspace, piped
/// output of another program) is unsure.
/// </summary>
internal static class DatabaseRules
{
    private sealed record Client(string[] InlineOptions, string[] FileOptions, string[] ValueOptions, bool PositionalSql = false);

    private static readonly Dictionary<string, Client> SqlClients = new(StringComparer.OrdinalIgnoreCase)
    {
        ["psql"] = new(["-c", "--command"], ["-f", "--file"], ["-h", "--host", "-p", "--port", "-U", "--username", "-d", "--dbname", "-v", "--set", "--variable", "-P", "--pset", "-o", "--output", "-L", "--log-file", "-F", "-R", "-T"]),
        ["mysql"] = new(["-e", "--execute"], [], ["-h", "--host", "-u", "--user", "-P", "--port", "-D", "--database", "-S", "--socket", "--default-character-set"]),
        ["mariadb"] = new(["-e", "--execute"], [], ["-h", "--host", "-u", "--user", "-P", "--port", "-D", "--database", "-S", "--socket"]),
        ["sqlcmd"] = new(["-Q", "-q"], ["-i"], ["-S", "-U", "-P", "-d", "-o", "-H", "-l", "-t", "-s", "-w", "-W", "-v", "-f", "-h", "-c", "-G", "-z", "-Z"]),
        ["osql"] = new(["-Q", "-q"], ["-i"], ["-S", "-U", "-P", "-d", "-o", "-H", "-l", "-t", "-s", "-w", "-n", "-c"]),
        ["sqlite3"] = new(["-cmd"], [], ["-separator", "-newline", "-nullvalue"], PositionalSql: true),
        ["duckdb"] = new(["-c", "-cmd", "-s"], ["-f", "-init"], [], PositionalSql: true),
        ["clickhouse-client"] = new(["-q", "--query"], ["--queries-file"], ["-h", "--host", "--port", "-u", "--user", "-d", "--database", "--format", "-f"]),
        ["snowsql"] = new(["-q", "--query"], ["-f", "--filename"], ["-a", "--accountname", "-u", "--username", "-d", "--dbname", "-s", "--schemaname", "-w", "--warehouse", "-r", "--rolename", "-c", "--connection"]),
        ["usql"] = new(["-c", "--command"], ["-f", "--file"], ["-o", "--out", "-v", "--set"]),
        ["cqlsh"] = new(["-e", "--execute"], ["-f", "--file"], ["-u", "--username", "-k", "--keyspace", "--cqlversion", "--request-timeout"]),
        ["isql"] = new([], [], [])
    };

    private static readonly HashSet<string> Dumpers = new(StringComparer.OrdinalIgnoreCase) { "pg_dump", "pg_dumpall", "mysqldump", "mariadb-dump", "mongodump", "mongoexport" };
    private static readonly HashSet<string> AlwaysForbidden = new(StringComparer.OrdinalIgnoreCase) { "dropdb", "dropuser", "createuser", "mysqladmin" };

    public static bool TryApply(string program, List<ShellWord> words, string raw, WalkState state)
    {
        var args = words.Skip(1).ToList();
        if (program == "clickhouse" && args.FirstOrDefault()?.Text == "client")
        {
            program = "clickhouse-client";
            args = args.Skip(1).ToList();
        }

        if (AlwaysForbidden.Contains(program))
        {
            if (program == "mysqladmin" && !args.Any(a => a.Text.Equals("drop", StringComparison.OrdinalIgnoreCase)))
            {
                state.Unsure("mysqladmin sunucu yönetimi komutu", raw);
                return true;
            }
            state.Findings.Add(DestructiveFindings.SqlForbidden, $"{program}: {DestructiveCommandClassifier.Shorten(raw)}");
            return true;
        }
        if (SqlClients.TryGetValue(program, out var client))
        {
            JudgeClient(program, client, args, raw, state);
            return true;
        }
        if (Dumpers.Contains(program))
        {
            var output = OptionValue(args, ["-f", "--file", "-r", "--result-file", "-o", "--out"]);
            if (output is not null && (output.IsUncertain || state.Exists(output))) state.Findings.Add(DestructiveFindings.Overwrite, DestructiveCommandClassifier.Shorten(raw));
            return true;
        }
        if (program is "pg_restore" or "mongorestore" or "mongoimport" or "createdb" or "bcp" or "influx" or "bq" or "mongosh" or "mongo" or "redis-cli")
        {
            NoSqlCommandRules.Judge(program, args, raw, state);
            return true;
        }
        return false;
    }

    private static void JudgeClient(string program, Client client, List<ShellWord> args, string raw, WalkState state)
    {
        var scripts = new List<string>();
        var positional = new List<ShellWord>();
        for (int i = 0; i < args.Count; i++)
        {
            var word = args[i];
            if (TakeOption(word, args, ref i, client.InlineOptions, out var inline))
            {
                if (inline is null || inline.IsUncertain) { state.Unsure($"{program}: SQL metni çalışma anında belirleniyor", raw); return; }
                scripts.Add(inline.Text);
                continue;
            }
            if (TakeOption(word, args, ref i, client.FileOptions, out var file))
            {
                foreach (var part in (file?.Text ?? string.Empty).Split(','))
                {
                    var read = file is null ? default : StdinSource.ReadFile(file with { Text = part }, state);
                    if (!read.Visible || read.Text is null) { state.Unsure($"{program}: SQL dosyası okunamadı ya da çalışma alanı dışında", raw); return; }
                    scripts.Add(read.Text);
                }
                continue;
            }
            if (TakeOption(word, args, ref i, client.ValueOptions, out _)) continue;
            if (!word.Text.StartsWith('-')) positional.Add(word);
        }

        if (client.PositionalSql && positional.Count > 1)
        {
            if (positional.Skip(1).Any(p => p.IsUncertain)) { state.Unsure($"{program}: SQL metni çalışma anında belirleniyor", raw); return; }
            scripts.AddRange(positional.Skip(1).Select(p => p.Text));
        }

        if (scripts.Count == 0)
        {
            var input = StdinSource.Resolve(state);
            if (input.Present && input.Visible && input.Text is not null) scripts.Add(input.Text);
            else
            {
                state.Unsure(input.Present
                    ? $"{program}: standart girdiden gelen SQL görülemiyor"
                    : $"{program}: SQL görünmüyor (etkileşimli oturum)", raw);
                return;
            }
        }

        foreach (var script in scripts)
        {
            if (program is "sqlite3" or "duckdb" && SqliteDotCommands(script, raw, state) is { } sql) SqlStatementClassifier.Classify(sql, raw, state);
            else if (program is not ("sqlite3" or "duckdb")) SqlStatementClassifier.Classify(script, raw, state);
        }
    }

    /// <summary>The SQL left after the dot-commands of sqlite3/duckdb; harmful or unknown dot-commands are unsure (null).</summary>
    private static string? SqliteDotCommands(string script, string raw, WalkState state)
    {
        var sql = new List<string>();
        foreach (var line in script.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith('.')) { sql.Add(line); continue; }
            var command = trimmed.Split(' ', 2)[0].ToLowerInvariant();
            if (command is ".tables" or ".schema" or ".headers" or ".mode" or ".indexes" or ".databases" or ".width" or ".nullvalue" or ".timer" or ".show" or ".help") continue;
            state.Unsure($"{command} komutu değerlendirilemiyor", raw);
            return null;
        }
        return string.Join('\n', sql);
    }

    /// <summary>
    /// Matches <c>-x value</c>, <c>-xvalue</c> (short options), <c>--name value</c> and <c>--name=value</c>.
    /// <paramref name="value"/> is null when the option has no value.
    /// </summary>
    internal static bool TakeOption(ShellWord word, List<ShellWord> args, ref int i, string[] names, out ShellWord? value)
    {
        value = null;
        foreach (var name in names)
        {
            if (word.Text == name)
            {
                if (i + 1 < args.Count) value = args[++i];
                return true;
            }
            if (name.StartsWith("--", StringComparison.Ordinal) && word.Text.StartsWith(name + "=", StringComparison.Ordinal))
            {
                value = word with { Text = word.Text[(name.Length + 1)..] };
                return true;
            }
            if (name.Length == 2 && name[0] == '-' && word.Text.Length > 2 && word.Text.StartsWith(name, StringComparison.Ordinal) && word.Text[1] != '-')
            {
                value = word with { Text = word.Text[2..] };
                return true;
            }
        }
        return false;
    }

    internal static ShellWord? OptionValue(List<ShellWord> args, string[] names)
    {
        for (int i = 0; i < args.Count; i++)
        {
            if (TakeOption(args[i], args, ref i, names, out var value)) return value;
        }
        return null;
    }
}
