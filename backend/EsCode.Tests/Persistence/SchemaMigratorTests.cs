using EsCode.Infrastructure.Persistence;
using EsCode.Infrastructure.Security;

namespace EsCode.Tests.Persistence;

public sealed class SchemaMigratorTests
{
    [Fact]
    public void FreshDatabase_IsMigratedToLatestVersion_AndSeeded()
    {
        using var temp = new TempDatabase();
        var db = temp.CreateInitialized();

        using var conn = db.OpenConnection();
        Assert.Equal(SchemaMigrator.LatestVersion, SchemaMigrator.GetVersion(conn));

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM llm_providers;";
        Assert.True(Convert.ToInt32(cmd.ExecuteScalar()) > 0, "default providers should be seeded");
    }

    [Fact]
    public void Migrate_IsIdempotent()
    {
        using var temp = new TempDatabase();
        var db = temp.CreateInitialized();

        var first = new SchemaMigrator(db).Migrate();
        var second = new SchemaMigrator(db).Migrate();

        Assert.Equal(SchemaMigrator.LatestVersion, first);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task LegacyDatabaseWithoutVersion_OpensAndKeepsItsData()
    {
        using var temp = new TempDatabase();

        // A database written by the pre-migration code: tables exist, user_version is still 0.
        var legacy = new SqliteConnectionFactory(temp.Path);
        using (var conn = legacy.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE kv_store (key TEXT PRIMARY KEY, json_value TEXT NOT NULL, updated_at TEXT NOT NULL);
                CREATE TABLE llm_providers (id TEXT PRIMARY KEY, json_value TEXT NOT NULL, updated_at TEXT NOT NULL);
                CREATE TABLE rules (id TEXT PRIMARY KEY, json_value TEXT NOT NULL);
                INSERT INTO llm_providers (id, json_value, updated_at)
                    VALUES ('legacy-provider', '{"id":"legacy-provider","name":"Legacy","baseUrl":"http://x","isEnabled":true,"models":[]}', '2026-01-01T00:00:00Z');
                INSERT INTO rules (id, json_value) VALUES ('r1', '{"id":"r1","name":"Old rule","content":"keep me"}');
                """;
            cmd.ExecuteNonQuery();
            Assert.Equal(0, SchemaMigrator.GetVersion(conn));
        }

        var db = SqliteConnectionFactory.CreateInitialized(temp.Path);

        using (var conn = db.OpenConnection())
        {
            Assert.Equal(SchemaMigrator.LatestVersion, SchemaMigrator.GetVersion(conn));
        }

        var providers = await new SettingsRepository(db, new DpapiSecretProtector()).GetProvidersAsync();
        Assert.Contains(providers, p => p.Id == "legacy-provider" && p.Name == "Legacy");

        var rules = await new CustomizationRepository(db).GetRulesAsync();
        Assert.Contains(rules, r => r.Id == "r1" && r.Content == "keep me");

        // Tables that did not exist in the legacy file were created by the baseline migration.
        var sessions = await new ChatSessionRepository(db).GetSessionsAsync();
        Assert.Empty(sessions);
    }
}
