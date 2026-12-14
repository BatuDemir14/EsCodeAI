namespace EsCode.Application.Services.Guards;

/// <summary>
/// ORM and migration CLIs (issue #52). Forbidden: commands that drop, reset or roll back (<c>dotnet ef database drop</c>,
/// <c>prisma migrate reset</c>, <c>prisma db push --force-reset/--accept-data-loss</c>, <c>knex migrate:rollback/down</c>,
/// <c>sequelize db:drop</c>/<c>db:migrate:undo*</c>/<c>db:seed:undo*</c>, <c>alembic downgrade</c>, <c>rails/rake db:drop/reset/rollback/
/// schema:load/purge/truncate_all/migrate:redo/migrate:down</c>, <c>flyway clean/undo</c>, <c>liquibase drop-all/rollback*</c>).
/// Status/listing commands are safe; everything else (applying migrations changes the schema) is unsure.
/// </summary>
internal static class MigrationRules
{
    public static bool TryApply(string program, List<ShellWord> words, string raw, WalkState state)
    {
        var args = words.Skip(1).Select(w => w.Text).Where(t => !t.StartsWith('-')).ToList();
        var flags = words.Skip(1).Select(w => w.Text).Where(t => t.StartsWith('-')).ToList();
        string? verdict;
        switch (program)
        {
            case "dotnet" when args.FirstOrDefault() == "ef":
                verdict = EfCore(args.Skip(1).ToList());
                break;
            case "dotnet-ef":
                verdict = EfCore(args);
                break;
            case "prisma":
                verdict = Prisma(args, flags);
                break;
            case "knex":
                verdict = args.FirstOrDefault() is { } k && (k.StartsWith("migrate:rollback", StringComparison.Ordinal) || k == "migrate:down") ? "forbid"
                    : args.FirstOrDefault() is "migrate:status" or "migrate:list" or "migrate:currentVersion" ? "safe" : "unsure";
                break;
            case "sequelize" or "sequelize-cli":
                var s = args.FirstOrDefault() ?? string.Empty;
                verdict = s == "db:drop" || s.StartsWith("db:migrate:undo", StringComparison.Ordinal) || s.StartsWith("db:seed:undo", StringComparison.Ordinal) ? "forbid"
                    : s == "db:migrate:status" ? "safe" : "unsure";
                break;
            case "alembic":
                verdict = args.FirstOrDefault() switch
                {
                    "downgrade" => "forbid",
                    "current" or "history" or "heads" or "show" or "branches" => "safe",
                    _ => "unsure"
                };
                break;
            case "rails" or "rake" or "bin/rails":
                verdict = args.Any(a => a is "db:drop" or "db:reset" or "db:rollback" or "db:schema:load" or "db:structure:load" or "db:purge" or "db:truncate_all" or "db:migrate:redo" or "db:migrate:down" or "db:migrate:reset")
                    ? "forbid" : args.All(a => a is "db:migrate:status" or "db:version") && args.Count > 0 ? "safe" : "unsure";
                break;
            case "flyway":
                verdict = args.Any(a => a is "clean" or "undo") ? "forbid" : args.All(a => a is "info" or "validate") && args.Count > 0 ? "safe" : "unsure";
                break;
            case "liquibase":
                verdict = args.Any(a => a.Equals("drop-all", StringComparison.OrdinalIgnoreCase) || a.Equals("dropAll", StringComparison.OrdinalIgnoreCase) || a.StartsWith("rollback", StringComparison.OrdinalIgnoreCase))
                    ? "forbid" : args.All(a => a is "status" or "history" or "validate" or "diff") && args.Count > 0 ? "safe" : "unsure";
                break;
            default:
                return false;
        }

        if (verdict == "forbid") state.Findings.Add(DestructiveFindings.SqlForbidden, DestructiveCommandClassifier.Shorten(raw));
        else if (verdict == "unsure") state.Unsure("Veritabanı şemasını veya verisini değiştirebilecek göç (migration) komutu", raw);
        return true;
    }

    private static string EfCore(List<string> args)
    {
        var joined = string.Join(' ', args.Take(2));
        if (joined == "database drop") return "forbid";
        if (joined is "migrations list" or "dbcontext info" or "dbcontext list" || args.FirstOrDefault() is "--version" or "--help") return "safe";
        // "database update <older>" rolls back; without a target it applies migrations: both change the schema.
        return "unsure";
    }

    private static string Prisma(List<string> args, List<string> flags)
    {
        var joined = string.Join(' ', args.Take(2));
        if (joined == "migrate reset" || (joined == "db push" && flags.Any(f => f is "--force-reset" or "--accept-data-loss"))) return "forbid";
        if (args.FirstOrDefault() is "generate" or "validate" or "version" || joined == "migrate status") return "safe";
        return "unsure";
    }
}
