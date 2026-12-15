using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// The database tools that do not take plain SQL: MongoDB shells (<c>mongosh</c>/<c>mongo</c>: method calls judged),
/// <c>redis-cli</c> (commands judged), BigQuery <c>bq</c>, <c>influx</c>, and restore/import tools.
/// Forbidden: Mongo <c>delete*</c>/<c>drop*</c>/<c>remove</c>/<c>renameCollection</c>, Redis <c>DEL</c>/<c>UNLINK</c>/<c>FLUSHDB</c>/<c>FLUSHALL</c>
/// (and the other element deletions <c>HDEL</c>, <c>SREM</c>, <c>ZREM*</c>, <c>LREM</c>, <c>GETDEL</c>, <c>XDEL</c>, <c>XTRIM</c>,
/// <c>LTRIM</c>), <c>bq rm</c>, <c>influx delete</c>, <c>pg_restore --clean</c>. Writes: Mongo insert/update/replace, Redis
/// <c>SET</c>-style commands; <c>updateMany({})</c> is unbounded. Anything else is unsure.
/// </summary>
internal static class NoSqlCommandRules
{
    private static readonly Regex MethodCall = new(@"\.\s*([A-Za-z_]\w*)\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex ForbiddenMongo = new(
        @"\b(delete(One|Many)?|drop\w*|remove|findOneAndDelete|findAndModify|renameCollection|deleteIndex\w*)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex UnboundedUpdate = new(@"\.\s*update(Many)?\s*\(\s*\{\s*\}", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> MongoWrites = new(StringComparer.Ordinal)
    {
        "insertOne", "insertMany", "insert", "updateOne", "updateMany", "update", "replaceOne", "findOneAndUpdate", "findOneAndReplace", "save"
    };

    private static readonly HashSet<string> MongoReads = new(StringComparer.Ordinal)
    {
        "find", "findOne", "aggregate", "count", "countDocuments", "estimatedDocumentCount", "distinct", "getCollection",
        "getCollectionNames", "getCollectionInfos", "getSiblingDB", "getName", "stats", "explain", "toArray", "limit", "sort",
        "skip", "pretty", "project", "projection", "hint", "batchSize", "next", "hasNext", "itcount", "size", "getIndexes",
        "listCollections", "listIndexes", "serverStatus", "version", "hostInfo", "hello", "isMaster", "stringify", "log",
        "parse", "keys", "getMongo", "getDB", "getDBNames", "map", "forEach", "max", "min", "comment", "collation"
    };

    private static readonly HashSet<string> RedisForbidden = new(StringComparer.OrdinalIgnoreCase)
    {
        "DEL", "UNLINK", "FLUSHDB", "FLUSHALL", "HDEL", "SREM", "ZREM", "ZREMRANGEBYSCORE", "ZREMRANGEBYRANK", "ZREMRANGEBYLEX",
        "LREM", "GETDEL", "XDEL", "XTRIM", "LTRIM"
    };

    private static readonly HashSet<string> RedisWrites = new(StringComparer.OrdinalIgnoreCase)
    {
        "SET", "SETEX", "PSETEX", "SETNX", "MSET", "MSETNX", "HSET", "HSETNX", "HMSET", "LPUSH", "RPUSH", "LPUSHX", "RPUSHX", "LSET",
        "LINSERT", "SADD", "ZADD", "INCR", "INCRBY", "INCRBYFLOAT", "DECR", "DECRBY", "APPEND", "EXPIRE", "PEXPIRE", "EXPIREAT",
        "PEXPIREAT", "PERSIST", "HINCRBY", "HINCRBYFLOAT", "ZINCRBY", "SETRANGE", "XADD", "PUBLISH", "SETBIT", "PFADD", "GEOADD"
    };

    private static readonly HashSet<string> RedisReads = new(StringComparer.OrdinalIgnoreCase)
    {
        "GET", "MGET", "HGET", "HGETALL", "HMGET", "HKEYS", "HVALS", "HLEN", "HEXISTS", "KEYS", "SCAN", "SSCAN", "HSCAN", "ZSCAN",
        "EXISTS", "TTL", "PTTL", "TYPE", "LRANGE", "LLEN", "LINDEX", "SMEMBERS", "SCARD", "SISMEMBER", "ZRANGE", "ZRANGEBYSCORE",
        "ZREVRANGE", "ZSCORE", "ZCARD", "INFO", "PING", "DBSIZE", "STRLEN", "GETRANGE", "ECHO", "TIME", "RANDOMKEY", "XRANGE",
        "XLEN", "PFCOUNT", "GETBIT", "BITCOUNT", "SELECT"
    };

    public static void Judge(string program, List<ShellWord> args, string raw, WalkState state)
    {
        var detail = DestructiveCommandClassifier.Shorten(raw);
        var texts = args.Select(a => a.Text).ToList();
        switch (program)
        {
            case "pg_restore" when texts.Any(t => t is "-c" or "--clean"):
            case "mongorestore" when texts.Contains("--drop"):
            case "bq" when texts.FirstOrDefault(t => !t.StartsWith('-')) is "rm":
            case "influx" when texts.Contains("delete"):
                state.Findings.Add(DestructiveFindings.SqlForbidden, detail);
                return;
            case "bq":
                var sub = texts.FirstOrDefault(t => !t.StartsWith('-'));
                if (sub is "ls" or "show" or "head" or "version" or "help") return;
                if (sub == "query")
                {
                    var sql = args.SkipWhile(a => a.Text != "query").Skip(1).Where(a => !a.Text.StartsWith("--", StringComparison.Ordinal)).ToList();
                    if (sql.Count > 0 && sql.All(a => !a.IsUncertain)) { SqlStatementClassifier.Classify(string.Join(' ', sql.Select(a => a.Text)), raw, state); return; }
                }
                state.Unsure($"bq {sub} değerlendirilemiyor", raw);
                return;
            case "mongosh" or "mongo":
                JudgeMongo(args, raw, state);
                return;
            case "redis-cli":
                JudgeRedis(args, raw, state);
                return;
            case "influx" when DatabaseRules.OptionValue(args, ["-execute", "--execute"]) is { IsUncertain: false } influxQl:
                SqlStatementClassifier.Classify(influxQl.Text, raw, state);
                return;
        }
        state.Unsure($"{program} veritabanına yazabilir; ne yapacağı değerlendirilemiyor", raw);
    }

    private static void JudgeMongo(List<ShellWord> args, string raw, WalkState state)
    {
        var scripts = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            if (DatabaseRules.TakeOption(args[i], args, ref i, ["--eval", "-e"], out var code))
            {
                if (code is null || code.IsUncertain) { state.Unsure("mongosh: kod çalışma anında belirleniyor", raw); return; }
                scripts.Add(code.Text);
            }
            else if (args[i].Text.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            {
                var read = StdinSource.ReadFile(args[i], state);
                if (!read.Visible || read.Text is null) { state.Unsure("mongosh: betik dosyası okunamadı", raw); return; }
                scripts.Add(read.Text);
            }
        }
        if (scripts.Count == 0)
        {
            var input = StdinSource.Resolve(state);
            if (!input.Present || !input.Visible || input.Text is null) { state.Unsure("mongosh: komutlar görünmüyor (etkileşimli oturum)", raw); return; }
            scripts.Add(input.Text);
        }

        foreach (var script in scripts)
        {
            var shown = DestructiveCommandClassifier.Shorten(script);
            // Deny direction: a forbidden method name ANYWHERE (also as a string, e.g. ["delete" + "Many"]) refuses the script.
            foreach (Match m in ForbiddenMongo.Matches(script))
            {
                state.Findings.Add(DestructiveFindings.SqlForbidden, $"{m.Value}: {shown}");
            }
            if (script.Contains("$out", StringComparison.Ordinal) || script.Contains("$merge", StringComparison.Ordinal)) state.Unsure("aggregate $out/$merge bir koleksiyona yazar", shown);
            if (script.Contains('[') || script.Contains("eval", StringComparison.Ordinal) || script.Contains("runCommand", StringComparison.Ordinal))
            {
                state.Unsure("Mongo betiği köşeli parantezle erişim, eval veya runCommand içeriyor", shown);
            }
            foreach (Match m in MethodCall.Matches(script))
            {
                var method = m.Groups[1].Value;
                if (MongoWrites.Contains(method))
                {
                    state.Findings.Add(UnboundedUpdate.IsMatch(script) ? DestructiveFindings.SqlUnbounded : DestructiveFindings.SqlWrite, $"{method}: {shown}");
                }
                else if (!MongoReads.Contains(method))
                {
                    state.Unsure($"Mongo metodu '{method}' değerlendirilemiyor", shown);
                }
            }
        }
    }

    private static void JudgeRedis(List<ShellWord> args, string raw, WalkState state)
    {
        var command = new List<ShellWord>();
        for (int i = 0; i < args.Count; i++)
        {
            var t = args[i].Text;
            if (command.Count == 0 && t.StartsWith('-'))
            {
                if (t is "-x" or "--pipe" or "--eval" or "--rdb" or "--functions-rdb") { state.Unsure($"redis-cli {t} değerlendirilemiyor", raw); return; }
                if (t is "-h" or "-p" or "-a" or "-n" or "-u" or "--user" or "--pass" or "-s" or "-r" or "-i") i++;
                continue;
            }
            command.Add(args[i]);
        }

        IEnumerable<string[]> lines;
        if (command.Count > 0)
        {
            if (command.Any(c => c.IsUncertain)) { state.Unsure("redis-cli: komut çalışma anında belirleniyor", raw); return; }
            lines = [command.Select(c => c.Text).ToArray()];
        }
        else
        {
            var input = StdinSource.Resolve(state);
            if (!input.Present || !input.Visible || input.Text is null) { state.Unsure("redis-cli: komutlar görünmüyor (etkileşimli oturum)", raw); return; }
            lines = input.Text.Split('\n').Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(l => l.Length > 0);
        }

        foreach (var line in lines)
        {
            var name = line[0];
            var shown = string.Join(' ', line);
            if (RedisForbidden.Contains(name)) state.Findings.Add(DestructiveFindings.SqlForbidden, $"{name.ToUpperInvariant()}: {shown}");
            else if (RedisWrites.Contains(name)) state.Findings.Add(DestructiveFindings.SqlWrite, $"{name.ToUpperInvariant()}: {shown}");
            else if (!RedisReads.Contains(name)) state.Unsure($"Redis komutu '{name}' değerlendirilemiyor", shown);
        }
    }
}
