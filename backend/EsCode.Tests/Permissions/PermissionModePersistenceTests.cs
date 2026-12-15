using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Persistence;
using EsCode.Tests.Agent;
using EsCode.Tests.Agent.Regression;
using EsCode.Tests.Persistence;

namespace EsCode.Tests.Permissions;

/// <summary>
/// The permission mode is stored per session (issue #55): new sessions take the settings default, the mode a turn
/// sends is kept for later turns, unknown values fail closed, and databases from before migration 7 keep working.
/// </summary>
public sealed class PermissionModePersistenceTests
{
    private static FuncLlm Answering() => new((_, _) => FuncLlm.Text("Nothing to do."));

    [Fact]
    public async Task NewSession_TakesTheDefaultFromTheSettings()
    {
        var llm = Answering();
        using var host = new AgentTestHost(llmClient: llm);
        await host.UpdateSettingsAsync(s => s.DefaultPermissionMode = PermissionModes.AcceptEdits);

        var run = await host.RunTurnAsync(llm, "agent", "hello", sessionId: "new-default");

        Assert.Equal(PermissionModes.AcceptEdits, run.Session!.PermissionMode);
    }

    [Fact]
    public async Task FreshSettings_DefaultToAsk()
    {
        var llm = Answering();
        using var host = new AgentTestHost(llmClient: llm);

        Assert.Equal(PermissionModes.Ask, (await host.Get<ISettingsService>().GetSettingsAsync()).DefaultPermissionMode);
        Assert.Equal(PermissionModes.Ask, (await host.RunTurnAsync(llm, "agent", "hello", sessionId: "fresh")).Session!.PermissionMode);
    }

    [Fact]
    public async Task ModeSentWithATurn_IsKept_ForLaterTurnsWithoutOne_AndOtherSessionsAreUnaffected()
    {
        var llm = Answering();
        using var host = new AgentTestHost(llmClient: llm);

        await host.RunTurnAsync(llm, "agent", "first", sessionId: "keep", permissionMode: PermissionModes.Auto);
        var later = await host.RunTurnAsync(llm, "agent", "second", sessionId: "keep");
        var other = await host.RunTurnAsync(llm, "agent", "elsewhere", sessionId: "other");

        Assert.Equal(PermissionModes.Auto, later.Session!.PermissionMode);
        Assert.Equal(PermissionModes.Ask, other.Session!.PermissionMode);
        var reloaded = await host.Get<IChatRepository>().GetSessionAsync("keep");
        Assert.Equal(PermissionModes.Auto, reloaded!.PermissionMode);
    }

    [Fact]
    public async Task UnknownMode_FromAClient_DoesNotChangeTheStoredMode()
    {
        var llm = Answering();
        using var host = new AgentTestHost(llmClient: llm);
        await host.RunTurnAsync(llm, "agent", "first", sessionId: "s", permissionMode: PermissionModes.AcceptEdits);

        var run = await host.RunTurnAsync(llm, "agent", "second", sessionId: "s", permissionMode: "bypass_everything");

        Assert.Equal(PermissionModes.AcceptEdits, run.Session!.PermissionMode);
    }

    [Fact]
    public async Task UnknownDefaultInTheSettings_FailsClosedToAsk()
    {
        var llm = Answering();
        using var host = new AgentTestHost(llmClient: llm);
        await host.UpdateSettingsAsync(s => s.DefaultPermissionMode = "yolo");

        Assert.Equal(PermissionModes.Ask, (await host.RunTurnAsync(llm, "agent", "hello", sessionId: "bad-default")).Session!.PermissionMode);
    }

    [Fact]
    public async Task Repository_RoundTripsTheMode_AndNullMeansNotSet()
    {
        using var temp = new TempDatabase();
        var repo = new ChatSessionRepository(temp.CreateInitialized());

        await repo.CreateOrUpdateSessionAsync(new ChatSession { Id = "a", PermissionMode = PermissionModes.Auto });
        await repo.CreateOrUpdateSessionAsync(new ChatSession { Id = "b" });
        await repo.CreateOrUpdateSessionAsync(new ChatSession { Id = "c", PermissionMode = "nonsense" });

        Assert.Equal(PermissionModes.Auto, (await repo.GetSessionAsync("a"))!.PermissionMode);
        Assert.Null((await repo.GetSessionAsync("b"))!.PermissionMode);
        Assert.Null((await repo.GetSessionAsync("c"))!.PermissionMode);
        Assert.Contains(await repo.GetSessionsAsync(), s => s.Id == "a" && s.PermissionMode == PermissionModes.Auto);
    }

    [Fact]
    public async Task Migration7_KeepsSessionsFromBefore_WithNoModeSet()
    {
        using var temp = new TempDatabase();
        var db = new SqliteConnectionFactory(temp.Path);
        Assert.Equal(6, new SchemaMigrator(db).MigrateTo(6));
        using (var conn = db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO chat_sessions (id, workspace_path, title, active_mode_id, created_at, updated_at)
                VALUES ('old', '', 'Old chat', 'agent', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
                """;
            cmd.ExecuteNonQuery();
        }

        Assert.Equal(SchemaMigrator.LatestVersion, new SchemaMigrator(db).Migrate());
        var old = await new ChatSessionRepository(db).GetSessionAsync("old");

        Assert.Equal("Old chat", old!.Title);
        Assert.Null(old.PermissionMode);
    }

    [Fact]
    public async Task SettingOnlyTheMode_KeepsTheSessionsUpdatedTime_AndItsPlaceInTheHistory()
    {
        using var temp = new TempDatabase();
        var repo = new ChatSessionRepository(temp.CreateInitialized());
        await repo.CreateOrUpdateSessionAsync(new ChatSession { Id = "older" });
        await Task.Delay(20);
        await repo.CreateOrUpdateSessionAsync(new ChatSession { Id = "newer" });
        var before = (await repo.GetSessionAsync("older"))!.UpdatedAtUtc;

        Assert.True(await repo.SetPermissionModeAsync("older", PermissionModes.Auto));
        Assert.False(await repo.SetPermissionModeAsync("missing", PermissionModes.Auto));

        var older = (await repo.GetSessionAsync("older"))!;
        Assert.Equal(PermissionModes.Auto, older.PermissionMode);
        Assert.Equal(before, older.UpdatedAtUtc);
        Assert.Equal(["newer", "older"], (await repo.GetSessionsAsync()).Select(s => s.Id));
    }
}
