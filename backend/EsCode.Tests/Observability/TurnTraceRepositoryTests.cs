using EsCode.Application.Models.Observability;
using EsCode.Infrastructure.Persistence;
using EsCode.Tests.Persistence;

namespace EsCode.Tests.Observability;

/// <summary>Storage of turn traces: lookup, session deletion, retention and size cap, and migration 6 on an existing database.</summary>
public sealed class TurnTraceRepositoryTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

    private static TurnTraceRecord Trace(string session, DateTime started, string? assistant = null, string? payload = null) => new()
    {
        SessionId = session,
        UserMessageId = "u-" + Guid.NewGuid().ToString("N")[..6],
        AssistantMessageId = assistant,
        StartedAtUtc = started,
        ModelId = "m",
        Outcome = "completed",
        Events = payload is null ? [] : [new TurnTraceEvent(0, "notice", payload)]
    };

    [Fact]
    public async Task Trace_IsFoundByAssistantOrUserMessage_AndDeletedWithItsSession()
    {
        using var temp = new TempDatabase();
        var repo = new TurnTraceRepository(temp.CreateInitialized());
        var trace = Trace("s1", Now, assistant: "a1");
        await repo.SaveAsync(trace, [new TraceRequestText(trace.Id, 0, "full request")]);

        Assert.Equal(trace.Id, (await repo.GetByMessageAsync("a1"))!.Id);
        Assert.Equal(trace.Id, (await repo.GetByMessageAsync(trace.UserMessageId))!.Id);
        Assert.Null(await repo.GetByMessageAsync("other"));
        Assert.Equal("full request", Assert.Single(await repo.GetRequestTextsAsync(trace.Id)).Text);

        await repo.DeleteForSessionAsync("s1");
        Assert.Null(await repo.GetByMessageAsync("a1"));
        Assert.Empty(await repo.GetRequestTextsAsync(trace.Id));
    }

    [Fact]
    public async Task Prune_RemovesTracesPastRetention()
    {
        using var temp = new TempDatabase();
        var repo = new TurnTraceRepository(temp.CreateInitialized());
        var old = Trace("s", Now.AddDays(-31));
        var recent = Trace("s", Now.AddDays(-29));
        await repo.SaveAsync(old, [new TraceRequestText(old.Id, 0, "x")]);
        await repo.SaveAsync(recent, []);

        Assert.Equal(1, await repo.PruneAsync(30, long.MaxValue, Now));

        var left = await repo.GetBySessionAsync("s");
        Assert.Equal(recent.Id, Assert.Single(left).Id);
        Assert.Empty(await repo.GetRequestTextsAsync(old.Id));
    }

    [Fact]
    public async Task Prune_RemovesOldestTracesUntilUnderTheSizeCap()
    {
        using var temp = new TempDatabase();
        var repo = new TurnTraceRepository(temp.CreateInitialized());
        var payload = new string('x', 4000);
        var traces = Enumerable.Range(0, 5).Select(i => Trace("s", Now.AddMinutes(i), payload: payload)).ToList();
        foreach (var t in traces) await repo.SaveAsync(t, []);
        long one = await repo.GetStoredBytesAsync() / 5;

        int removed = await repo.PruneAsync(30, one * 2 + one / 2, Now.AddMinutes(10));

        Assert.Equal(3, removed);
        Assert.Equal(traces.TakeLast(2).Select(t => t.Id), (await repo.GetBySessionAsync("s")).Select(t => t.Id));
        Assert.True(await repo.GetStoredBytesAsync() <= one * 2 + one / 2);
    }

    [Fact]
    public async Task Migration6_UpgradesAVersion5Database_KeepingItsData()
    {
        using var temp = new TempDatabase();
        var factory = new SqliteConnectionFactory(temp.Path);
        Assert.Equal(5, new SchemaMigrator(factory).MigrateTo(5));
        using (var conn = factory.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO chat_sessions (id, workspace_path, title, active_mode_id, created_at, updated_at)
                    VALUES ('keep-session', '/w', 'Kept', 'agent', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
                INSERT INTO chat_messages (id, session_id, json_value, created_at)
                    VALUES ('keep-msg', 'keep-session', '{"id":"keep-msg","sessionId":"keep-session","role":"user","content":"hello"}', '2026-01-01T00:00:00Z');
                """;
            cmd.ExecuteNonQuery();
        }

        var db = SqliteConnectionFactory.CreateInitialized(temp.Path);

        using (var conn = db.OpenConnection())
        {
            // Migrated up to the latest version (6 added turn traces; later migrations keep this data too).
            Assert.Equal(SchemaMigrator.LatestVersion, SchemaMigrator.GetVersion(conn));
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM chat_messages WHERE id = 'keep-msg';";
            Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
            cmd.CommandText = "SELECT COUNT(*) FROM turn_traces;";
            Assert.Equal(0L, Convert.ToInt64(cmd.ExecuteScalar()));
        }
        var repo = new TurnTraceRepository(db);
        await repo.SaveAsync(Trace("keep-session", Now, "a"), []);
        Assert.Single(await repo.GetBySessionAsync("keep-session"));
    }
}
