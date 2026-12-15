using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Persistence;
using EsCode.Tests.Persistence;

namespace EsCode.Tests.Sessions;

/// <summary>
/// Rename and pin (issue #60) are stored, never move a session by changing its updated time, and pinned sessions
/// are listed first; databases from before migration 8 keep their sessions unpinned.
/// </summary>
public sealed class SessionRenamePinTests
{
    private static async Task<ChatSessionRepository> SeedAsync(TempDatabase temp, params string[] oldestFirst)
    {
        var repo = new ChatSessionRepository(temp.CreateInitialized());
        var start = DateTime.UtcNow.AddHours(-1);
        for (var i = 0; i < oldestFirst.Length; i++)
        {
            await repo.CreateOrUpdateSessionAsync(new ChatSession { Id = oldestFirst[i], Title = oldestFirst[i] });
            await repo.AppendMessageAsync(new ChatMessage
            {
                SessionId = oldestFirst[i],
                Content = "hi",
                CreatedAtUtc = start.AddMinutes(i)
            });
        }
        return repo;
    }

    [Fact]
    public async Task Rename_IsStored_AndKeepsTheUpdatedTimeAndTheHistoryOrder()
    {
        using var temp = new TempDatabase();
        var repo = await SeedAsync(temp, "older", "newer");
        var before = (await repo.GetSessionAsync("older"))!.UpdatedAtUtc;

        Assert.True(await repo.RenameSessionAsync("older", "Ödeme hatası"));
        Assert.False(await repo.RenameSessionAsync("missing", "x"));

        var older = (await repo.GetSessionAsync("older"))!;
        Assert.Equal("Ödeme hatası", older.Title);
        Assert.Equal(before, older.UpdatedAtUtc);
        Assert.Equal(["newer", "older"], (await repo.GetSessionsAsync()).Select(s => s.Id));
    }

    [Fact]
    public async Task Pin_ListsThePinnedSessionFirst_WithoutChangingItsUpdatedTime_AndUnpinRestoresTheOrder()
    {
        using var temp = new TempDatabase();
        var repo = await SeedAsync(temp, "a", "b", "c");
        var before = (await repo.GetSessionAsync("a"))!.UpdatedAtUtc;

        Assert.True(await repo.SetPinnedAsync("a", true));
        Assert.False(await repo.SetPinnedAsync("missing", true));

        var pinned = (await repo.GetSessionAsync("a"))!;
        Assert.True(pinned.IsPinned);
        Assert.Equal(before, pinned.UpdatedAtUtc);
        Assert.Equal(["a", "c", "b"], (await repo.GetSessionsAsync()).Select(s => s.Id));
        Assert.Equal(["a", "c", "b"], (await repo.GetSessionsAsync(workspacePath: "")).Select(s => s.Id));

        Assert.True(await repo.SetPinnedAsync("a", false));
        Assert.Equal(["c", "b", "a"], (await repo.GetSessionsAsync()).Select(s => s.Id));
    }

    [Fact]
    public async Task PinnedSessions_ComeFirst_InTheWorkspaceList_Too()
    {
        using var temp = new TempDatabase();
        var repo = new ChatSessionRepository(temp.CreateInitialized());
        await repo.CreateOrUpdateSessionAsync(new ChatSession { Id = "w1", WorkspaceId = "ws", WorkspacePath = "/p" });
        await Task.Delay(20);
        await repo.CreateOrUpdateSessionAsync(new ChatSession { Id = "w2", WorkspaceId = "ws", WorkspacePath = "/p" });

        await repo.SetPinnedAsync("w1", true);

        Assert.Equal(["w1", "w2"], (await repo.GetSessionsForWorkspaceAsync("ws")).Select(s => s.Id));
    }

    [Fact]
    public async Task ATurnsUpsert_KeepsTheRenamedTitle_AndThePin()
    {
        using var temp = new TempDatabase();
        var repo = await SeedAsync(temp, "s");
        await repo.RenameSessionAsync("s", "Yeni ad");
        await repo.SetPinnedAsync("s", true);

        // What the turn initializer does: load the session, change mode/model, store it again.
        var loaded = (await repo.GetSessionAsync("s"))!;
        loaded.ActiveModeId = "plan";
        await repo.CreateOrUpdateSessionAsync(loaded);

        var reloaded = (await repo.GetSessionAsync("s"))!;
        Assert.Equal("Yeni ad", reloaded.Title);
        Assert.True(reloaded.IsPinned);
    }

    [Fact]
    public async Task Migration8_KeepsSessionsFromBefore_Unpinned_AndNotForked()
    {
        using var temp = new TempDatabase();
        var db = new SqliteConnectionFactory(temp.Path);
        Assert.Equal(7, new SchemaMigrator(db).MigrateTo(7));
        using (var conn = db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO chat_sessions (id, workspace_path, title, active_mode_id, created_at, updated_at, permission_mode)
                VALUES ('old', '', 'Eski sohbet', 'agent', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z', 'auto');
                """;
            cmd.ExecuteNonQuery();
        }

        Assert.Equal(8, new SchemaMigrator(db).Migrate());
        var repo = new ChatSessionRepository(db);
        var old = (await repo.GetSessionAsync("old"))!;

        Assert.Equal("Eski sohbet", old.Title);
        Assert.Equal(PermissionModes.Auto, old.PermissionMode);
        Assert.False(old.IsPinned);
        Assert.Null(old.ForkedFromSessionId);
        Assert.True(await repo.SetPinnedAsync("old", true));
        Assert.True((await repo.GetSessionAsync("old"))!.IsPinned);
    }
}
