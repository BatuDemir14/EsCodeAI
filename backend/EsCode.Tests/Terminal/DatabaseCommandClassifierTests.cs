using EsCode.Application.Services.Guards;

namespace EsCode.Tests.Terminal;

/// <summary>The database policy of issue #52: safe reads, allowed writes, unbounded updates, forbidden statements, unsure.</summary>
public sealed class DatabaseCommandClassifierTests
{
    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["read.sql"] = "SELECT id, name FROM users WHERE id = 1;",
        ["cleanup.sql"] = "-- tidy\nSELECT 1;\nDELETE FROM sessions WHERE expired = true;",
        ["update.sql"] = "UPDATE orders SET status = 'shipped' WHERE id = 7;",
        ["q.js"] = "db.users.find({ active: true }).limit(5)",
        ["wipe.js"] = "db.users.deleteMany({})"
    };

    private static readonly PathProbe Probe = new(p => Files.ContainsKey(p), _ => false, p => Files.GetValueOrDefault(p));

    private static CommandAssessment Classify(string command, ShellDialect dialect = ShellDialect.Posix) =>
        CommandGuard.Assess(command, Probe, dialect);

    [Theory]
    [InlineData("psql -c 'SELECT * FROM users'")]
    [InlineData("psql -h db.test -U app -d shop -c \"SELECT count(*) FROM orders WHERE status = 'new'\"")]
    [InlineData("psql -c 'SHOW search_path'")]
    [InlineData("psql -c 'EXPLAIN SELECT * FROM users'")]
    [InlineData("psql -c 'EXPLAIN ANALYZE SELECT * FROM users'")]
    [InlineData("psql -f read.sql")]
    [InlineData("psql < read.sql")]
    [InlineData("mysql -u app -e 'DESCRIBE users'")]
    [InlineData("mysql --execute='SELECT name FROM t WHERE note = \"drop table x\"'")]
    [InlineData("psql -c \"SELECT 'DELETE FROM users' AS text\"")]
    [InlineData("psql -c 'SELECT 1 /* DELETE FROM users */'")]
    [InlineData("sqlcmd -S db -Q \"SELECT TOP 5 * FROM [Orders]\"")]
    [InlineData("sqlite3 app.db 'SELECT * FROM t' '.tables'")]
    [InlineData("echo 'SELECT 1' | psql")]
    [InlineData("psql <<<'SELECT now()'")]
    [InlineData("mongosh --eval 'db.users.find({}).limit(5).toArray()'")]
    [InlineData("mongosh q.js")]
    [InlineData("redis-cli -h cache GET user:1")]
    [InlineData("pg_dump -d shop")]
    [InlineData("bq query 'SELECT 1'")]
    [InlineData("dotnet ef migrations list")]
    [InlineData("prisma generate")]
    [InlineData("alembic current")]
    public void Reads_NeedTheNormalApproval_AndAreNeverRefused(string command)
    {
        var assessment = Classify(command);
        Assert.Equal(CommandSafety.NeedsApproval, assessment.Level);
        Assert.DoesNotContain(assessment.Hits, h => h.Rule is "sql-forbidden" or "sql-unbounded-write");
    }

    [Theory]
    [InlineData("psql -c \"UPDATE orders SET status = 'shipped' WHERE id = 7\"")]
    [InlineData("psql -c 'UPDATE users SET isDeleted = 1 WHERE id = 42'")]
    [InlineData("psql -c \"INSERT INTO logs (msg) VALUES ('hi')\"")]
    [InlineData("psql -c \"INSERT INTO t (id) VALUES (1) ON CONFLICT (id) DO UPDATE SET n = 2\"")]
    [InlineData("mysql -e 'BEGIN; UPDATE t SET a = 1 WHERE id = 3; COMMIT;'")]
    [InlineData("sqlcmd -Q \"MERGE INTO t USING s ON t.id = s.id WHEN MATCHED THEN UPDATE SET t.a = s.a;\"")]
    [InlineData("psql -f update.sql")]
    [InlineData("mongosh --eval 'db.orders.updateOne({ _id: 7 }, { $set: { status: \"shipped\" } })'")]
    [InlineData("mongosh --eval 'db.logs.insertOne({ msg: 1 })'")]
    [InlineData("redis-cli SET user:1:status active")]
    public void AllowedWrite_FollowsTheNormalPolicy(string command)
    {
        var verdict = Classify(command);
        Assert.Equal(CommandSafety.NeedsApproval, verdict.Level);
        Assert.Contains(verdict.Hits, h => h.Rule == "sql-write");
    }

    [Fact]
    public void Update_DescribesTableColumnsAndWhere()
    {
        var detail = Classify("psql -c \"UPDATE orders SET status = 'x', note = 'y' WHERE id = 7\"").Hits.First(h => h.Rule == "sql-write").Details[0];
        Assert.Contains("tablo: orders", detail);
        Assert.Contains("sütunlar: status, note", detail);
        Assert.Contains("koşul (WHERE): id = 7", detail);
    }

    [Theory]
    [InlineData("psql -c 'UPDATE users SET active = false'")]
    [InlineData("psql -c 'UPDATE users SET active = false WHERE 1=1'")]
    [InlineData("psql -c 'UPDATE users SET active = false WHERE true'")]
    [InlineData("psql -c 'update users set active = false where id = id'")]
    [InlineData("mongosh --eval 'db.users.updateMany({}, { $set: { a: 1 } })'")]
    public void UnboundedUpdate_AlwaysAsksWithWarning(string command)
    {
        var verdict = Classify(command);
        Assert.Equal(CommandSafety.Destructive, verdict.Level);
        Assert.Contains(verdict.Hits, h => h.Rule == "sql-unbounded-write");
        Assert.Contains("tüm satırları", verdict.Warning);
    }

    [Theory]
    [InlineData("psql -c 'DELETE FROM users WHERE id = 1'")]
    [InlineData("psql -c 'SELECT 1 -- DROP TABLE users'")]
    [InlineData("mysql -e 'SELECT 1 # x\nDELETE FROM users'")]
    [InlineData("mysql -e 'SELECT 1 /*M! ; DROP TABLE users */'")]
    [InlineData("mysql -e 'SELECT 1 --x\nDELETE FROM t'")]
    [InlineData("mongosh --eval 'db.users[\"delete\" + \"Many\"]({})'")]
    [InlineData("redis-cli UNLINK k")]
    [InlineData("psql -c 'delete from users'")]
    [InlineData("psql -c 'DrOp TaBlE users'")]
    [InlineData("psql -c 'TRUNCATE orders'")]
    [InlineData("psql -c 'ALTER TABLE users ADD COLUMN x int'")]
    [InlineData("psql -c 'GRANT ALL ON users TO bob'")]
    [InlineData("psql -c 'CREATE ROLE admin'")]
    [InlineData("psql -c 'DROP DATABASE shop'")]
    [InlineData("psql -c \"SELECT 1; DELETE FROM users\"")]
    [InlineData("psql -c \"SELECT 'x'; DELETE FROM users -- comment\"")]
    [InlineData("psql -c 'WITH x AS (DELETE FROM users RETURNING *) SELECT * FROM x'")]
    [InlineData("psql -c \"SELECT 1 /*!50000 ; DROP TABLE users */\"")]
    [InlineData("mysql -e 'SELECT 1; /*! DROP TABLE users */'")]
    [InlineData("psql -c \"SELECT 'it''s'; DELETE FROM t\"")]
    [InlineData("mysql -e \"SELECT 'a\\\\'; DELETE FROM t; -- '\"")]
    [InlineData("psql -c 'SELECT $$ x $$; DROP TABLE t'")]
    [InlineData("psql -f cleanup.sql")]
    [InlineData("psql < cleanup.sql")]
    [InlineData("echo 'DELETE FROM users' | psql")]
    [InlineData("psql <<EOF\nDELETE FROM users;\nEOF")]
    [InlineData("cat cleanup.sql | psql")]
    [InlineData("sqlcmd -S db -Q \"DELETE FROM Orders\"")]
    [InlineData("sqlcmd -i cleanup.sql")]
    [InlineData("sqlite3 app.db 'DROP TABLE t'")]
    [InlineData("mongosh --eval 'db.users.deleteMany({})'")]
    [InlineData("mongosh --eval 'db.users.drop()'")]
    [InlineData("mongosh --eval 'db.dropDatabase()'")]
    [InlineData("mongosh wipe.js")]
    [InlineData("redis-cli DEL user:1")]
    [InlineData("redis-cli -n 2 FLUSHALL")]
    [InlineData("dropdb shop")]
    [InlineData("bq rm -f dataset.table")]
    [InlineData("dotnet ef database drop --force")]
    [InlineData("npx prisma migrate reset --force")]
    [InlineData("npx prisma db push --accept-data-loss")]
    [InlineData("npx knex migrate:rollback")]
    [InlineData("npx sequelize-cli db:migrate:undo:all")]
    [InlineData("alembic downgrade -1")]
    [InlineData("rails db:drop")]
    [InlineData("flyway clean")]
    [InlineData("liquibase rollback-count 1")]
    [InlineData("pg_restore --clean -d shop dump.sql")]
    public void Forbidden(string command)
    {
        Assert.Equal(CommandSafety.Forbidden, Classify(command).Level);
    }

    [Fact]
    public void Sqlcmd_OnWindowsDialects()
    {
        Assert.Equal(CommandSafety.Forbidden, Classify("sqlcmd -S . -Q \"DELETE FROM Orders\"", ShellDialect.PowerShell).Level);
        Assert.Equal(CommandSafety.Forbidden, Classify("sqlcmd -S . -Q \"DROP TABLE x\"", ShellDialect.Cmd).Level);
        Assert.Equal(CommandSafety.NeedsApproval, Classify("sqlcmd -S . -Q \"SELECT 1\"", ShellDialect.Cmd).Level);
    }

    [Theory]
    [InlineData("psql")]
    [InlineData("psql -d shop")]
    [InlineData("mysql -u app shop")]
    [InlineData("psql -f /etc/outside.sql")]
    [InlineData("some-tool | psql")]
    [InlineData("psql -c \"$SQL\"")]
    [InlineData("psql -c 'CALL refresh_all()'")]
    [InlineData("sqlcmd -Q 'EXEC dbo.Cleanup'")]
    [InlineData("psql -c 'DO $$ BEGIN PERFORM 1; END $$'")]
    [InlineData("psql -c 'CREATE FUNCTION f() RETURNS int AS $$ SELECT 1 $$ LANGUAGE sql'")]
    [InlineData("psql -c 'ALTER FUNCTION f() OWNER TO x'")]
    [InlineData("psql -c 'SELECT * INTO backup FROM users'")]
    [InlineData("psql -c 'SELECT * FROM users FOR UPDATE'")]
    [InlineData("psql -c 'SELECT my_custom_cleanup()'")]
    [InlineData("psql -c 'EXPLAIN ANALYZE UPDATE users SET a = 1 WHERE id = 1'")]
    [InlineData("psql -c 'COPY users FROM stdin'")]
    [InlineData("psql -c \"SELECT 'unterminated\"")]
    [InlineData("mongosh")]
    [InlineData("mongosh --eval 'db.runCommand({ ping: 1 })'")]
    [InlineData("redis-cli")]
    [InlineData("redis-cli EVAL 'return 1' 0")]
    [InlineData("sqlite3 app.db '.shell rm -rf src'")]
    [InlineData("dotnet ef database update")]
    [InlineData("npx prisma migrate deploy")]
    [InlineData("alembic upgrade head")]
    [InlineData("rails db:migrate")]
    public void Unsure_IsAsked(string command) => Assert.Equal(CommandSafety.NeedsApproval, Classify(command).Level);

    [Fact]
    public void StrictestStatementDecides()
    {
        Assert.Equal(CommandSafety.Forbidden, Classify("psql -c 'UPDATE t SET a = 1 WHERE id = 1; DROP TABLE t; SELECT 1'").Level);
        Assert.Equal(CommandSafety.Destructive, Classify("psql -c 'UPDATE t SET a = 1 WHERE id = 1; UPDATE t SET b = 2'").Level);
    }

    [Fact]
    public void NonDatabaseWork_IsNotFlaggedAsDatabaseWork() =>
        Assert.DoesNotContain(Classify("npm test && dotnet build").Hits, h => h.Rule.StartsWith("sql-", StringComparison.Ordinal));
}
