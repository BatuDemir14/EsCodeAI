using EsCode.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace EsCode.Tests.Persistence;

/// <summary>Upgrade from schema version 1 (single folder) to version 2 (workspaces with roots).</summary>
public sealed class WorkspaceMigrationTests : IDisposable
{
    private readonly TempDatabase _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>A database as version 1 of the application left it: baseline schema only, then the given rows.</summary>
    private SqliteConnectionFactory CreateVersion1Database(string seedSql)
    {
        var legacy = new SqliteConnectionFactory(_temp.Path);
        Assert.Equal(1, new SchemaMigrator(legacy).MigrateTo(1));

        using var conn = legacy.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = seedSql;
        cmd.ExecuteNonQuery();

        using var columns = conn.CreateCommand();
        columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info('chat_sessions') WHERE name = 'workspace_id';";
        Assert.Equal(0L, columns.ExecuteScalar());
        return legacy;
    }

    [Fact]
    public async Task OldSingleFolderDatabase_BecomesSingleRootWorkspace_WithSessionsBound_AndNoDataLost()
    {
        CreateVersion1Database("""
            INSERT INTO kv_store (key, json_value, updated_at) VALUES
                ('app_settings', '{"activeWorkspacePath":"/home/dev/shop-api","theme":"light","maxToolIterations":17}', '2026-01-01T00:00:00Z');
            INSERT INTO llm_providers (id, json_value, updated_at) VALUES
                ('keep-provider', '{"id":"keep-provider","name":"Kept","baseUrl":"http://x","isEnabled":true,"models":[]}', '2026-01-01T00:00:00Z');
            INSERT INTO chat_sessions (id, workspace_path, title, active_mode_id, provider_id, model_id, created_at, updated_at) VALUES
                ('s-api-1', '/home/dev/shop-api', 'Api one', 'agent', NULL, NULL, '2026-01-01T00:00:00Z', '2026-01-03T00:00:00Z'),
                ('s-api-2', '/home/dev/shop-api/', 'Api two', 'ask', 'p', 'm', '2026-01-01T00:00:00Z', '2026-01-02T00:00:00Z'),
                ('s-mobil', '/home/dev/shop-mobil', 'Mobil', 'agent', NULL, NULL, '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z'),
                ('s-none', '', 'No folder', 'agent', NULL, NULL, '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
            INSERT INTO chat_messages (id, session_id, json_value, created_at) VALUES
                ('m1', 's-api-1', '{"id":"m1","sessionId":"s-api-1","role":"user","content":"old message"}', '2026-01-01T00:00:00Z');
            INSERT INTO pending_diffs (id, workspace_path, relative_path, status, json_value, created_at) VALUES
                ('d1', '/home/dev/shop-api', 'a.cs', 0, '{"id":"d1","workspacePath":"/home/dev/shop-api","relativePath":"a.cs","status":0}', '2026-01-01T00:00:00Z');
            """);

        var db = SqliteConnectionFactory.CreateInitialized(_temp.Path);

        using (var conn = db.OpenConnection())
        {
            Assert.Equal(SchemaMigrator.LatestVersion, SchemaMigrator.GetVersion(conn));
            Assert.True(SchemaMigrator.LatestVersion >= 2);
        }

        var workspaces = await new WorkspaceRepository(db).GetAllAsync();
        Assert.Equal(2, workspaces.Count);
        var api = Assert.Single(workspaces, w => w.Name == "shop-api");
        var mobil = Assert.Single(workspaces, w => w.Name == "shop-mobil");
        var apiRoot = Assert.Single(api.Roots);
        Assert.Equal(("shop-api", "/home/dev/shop-api"), (apiRoot.Name, apiRoot.Path));
        Assert.Equal("/home/dev/shop-mobil", Assert.Single(mobil.Roots).Path);

        var settings = await new SettingsRepository(db, _temp.CreateProtector()).GetSettingsAsync();
        Assert.Equal(api.Id, settings.ActiveWorkspaceId);
        Assert.Equal("/home/dev/shop-api", settings.ActiveWorkspacePath);
        Assert.Equal("light", settings.Theme);
        Assert.Equal(17, settings.MaxToolIterations);

        var sessions = new ChatSessionRepository(db);
        var apiOne = await sessions.GetSessionAsync("s-api-1");
        Assert.Equal(api.Id, apiOne!.WorkspaceId);
        Assert.Equal("/home/dev/shop-api", apiOne.WorkspacePath);
        Assert.Equal("Api one", apiOne.Title);
        Assert.Equal("old message", Assert.Single(apiOne.Messages).Content);
        Assert.Equal(api.Id, (await sessions.GetSessionAsync("s-api-2"))!.WorkspaceId);
        Assert.Equal(mobil.Id, (await sessions.GetSessionAsync("s-mobil"))!.WorkspaceId);
        Assert.Null((await sessions.GetSessionAsync("s-none"))!.WorkspaceId);

        Assert.Equal(
            new[] { "s-api-1", "s-api-2", "s-none" },
            (await sessions.GetSessionsForWorkspaceAsync(api.Id)).Select(s => s.Id).ToArray());
        Assert.Equal(4, (await sessions.GetSessionsAsync()).Count);

        Assert.Contains(await new SettingsRepository(db, _temp.CreateProtector()).GetProvidersAsync(), p => p.Id == "keep-provider");
        using (var conn = db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM pending_diffs WHERE id = 'd1' AND workspace_path = '/home/dev/shop-api';";
            Assert.Equal(1L, cmd.ExecuteScalar());
        }
    }

    [Fact]
    public async Task ActiveFolderWithoutSessions_StillBecomesAWorkspace()
    {
        CreateVersion1Database("""
            INSERT INTO kv_store (key, json_value, updated_at) VALUES
                ('app_settings', '{"activeWorkspacePath":"C:\\Projects\\Shop\\"}', '2026-01-01T00:00:00Z');
            """);

        var db = SqliteConnectionFactory.CreateInitialized(_temp.Path);

        var workspace = Assert.Single(await new WorkspaceRepository(db).GetAllAsync());
        Assert.Equal("Shop", workspace.Name);
        Assert.Equal(@"C:\Projects\Shop", Assert.Single(workspace.Roots).Path);
        var settings = await new SettingsRepository(db, _temp.CreateProtector()).GetSettingsAsync();
        Assert.Equal(workspace.Id, settings.ActiveWorkspaceId);
    }

    [Fact]
    public async Task DatabaseWithoutAnyFolder_GetsTheTables_AndNoWorkspace()
    {
        CreateVersion1Database("""
            INSERT INTO kv_store (key, json_value, updated_at) VALUES ('app_settings', '{"activeWorkspacePath":""}', '2026-01-01T00:00:00Z');
            """);

        var db = SqliteConnectionFactory.CreateInitialized(_temp.Path);

        Assert.Empty(await new WorkspaceRepository(db).GetAllAsync());
        Assert.Null((await new SettingsRepository(db, _temp.CreateProtector()).GetSettingsAsync()).ActiveWorkspaceId);
    }

    [Fact]
    public void Migration_RunsOnce()
    {
        CreateVersion1Database("""
            INSERT INTO chat_sessions (id, workspace_path, title, active_mode_id, created_at, updated_at)
                VALUES ('s1', '/home/dev/app', 'One', 'agent', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
            """);

        var db = SqliteConnectionFactory.CreateInitialized(_temp.Path);
        new SchemaMigrator(db).Migrate();
        SqliteConnection.ClearAllPools();
        SqliteConnectionFactory.CreateInitialized(_temp.Path);

        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM workspaces;";
        Assert.Equal(1L, cmd.ExecuteScalar());
    }
}
