using System.Diagnostics;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Persistence;
using EsCode.Tests.Persistence;
using Xunit.Abstractions;

namespace EsCode.Tests.Checkpoints;

/// <summary>Retention, clean-up, cost of a snapshot, and the schema upgrade.</summary>
public sealed class CheckpointLifecycleTests : IDisposable
{
    private readonly CheckpointTestHost _host = new();
    private readonly ITestOutputHelper _output;

    public CheckpointLifecycleTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public void Dispose() => _host.Dispose();

    private bool CommitExists(string commit)
    {
        try
        {
            _host.ShadowGit(null, "cat-file", "-e", commit + "^{commit}");
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    [Fact]
    public async Task Prune_RemovesOldCheckpointsAndTheirData_AndKeepsNewerOnes()
    {
        await _host.CreateSessionAsync("s1");
        _host.Write("a.txt", "old state with content that only the old snapshot has\n");
        var old = await _host.CaptureAsync("s1");
        await Task.Delay(20);
        var cutoff = DateTime.UtcNow;
        await Task.Delay(20);
        _host.Write("a.txt", "new state\n");
        var recent = await _host.CaptureAsync("s1");

        int removed = await _host.Checkpoints.PruneAsync(cutoff);

        Assert.Equal(1, removed);
        Assert.Equal([recent.Id], (await _host.Checkpoints.ListAsync("s1"))!.Checkpoints.Select(c => c.Id));
        Assert.False(CommitExists(old.CommitHash));
        Assert.True(CommitExists(recent.CommitHash));
        Assert.Equal(CheckpointOutcome.NotFound, (await _host.Checkpoints.RestoreAsync("s1", old.Id, false)).Status);

        _host.Write("a.txt", "later\n");
        Assert.Equal(CheckpointOutcome.Ok, (await _host.Checkpoints.RestoreAsync("s1", recent.Id, false)).Status);
        Assert.Equal("new state\n", _host.Read("a.txt"));
    }

    [Fact]
    public void Retention_DefaultsToThirtyDays()
    {
        var options = _host.Get<EsCode.Infrastructure.Checkpoints.CheckpointStoreOptions>();
        Assert.Equal(TimeSpan.FromDays(30), options.Retention);
        Assert.Equal(5 * 1024 * 1024, options.MaxFileBytes);
    }

    [Fact]
    public async Task DeletingASession_RemovesItsCheckpoints_AndLeavesOtherSessionsAlone()
    {
        await _host.CreateSessionAsync("doomed");
        await _host.CreateSessionAsync("kept");
        _host.Write("a.txt", "one\n");
        var doomed = await _host.CaptureAsync("doomed");
        _host.Write("a.txt", "two\n");
        var kept = await _host.CaptureAsync("kept");

        await _host.Checkpoints.DeleteForSessionAsync("doomed");

        Assert.Empty((await _host.Checkpoints.ListAsync("doomed"))!.Checkpoints);
        Assert.False(CommitExists(doomed.CommitHash));
        Assert.Single((await _host.Checkpoints.ListAsync("kept"))!.Checkpoints);
        Assert.True(CommitExists(kept.CommitHash));
    }

    [Fact]
    public async Task Snapshot_OfAFewThousandFiles_IsFastEnoughForEveryTurn()
    {
        await _host.CreateSessionAsync("perf");
        const int files = 3000;
        for (int i = 0; i < files; i++)
        {
            _host.Write($"src/module{i % 60:00}/file{i:0000}.cs", $"// file {i}\nclass C{i} {{ int value = {i}; }}\n");
        }

        var first = Stopwatch.StartNew();
        var initial = await _host.CaptureAsync("perf");
        first.Stop();

        // The usual case: a handful of files changed since the previous message.
        for (int i = 0; i < 5; i++) _host.Write($"src/module{i:00}/file{i:0000}.cs", "// changed\n");
        var next = Stopwatch.StartNew();
        var incremental = await _host.CaptureAsync("perf");
        next.Stop();

        var unchanged = Stopwatch.StartNew();
        await _host.CaptureAsync("perf");
        unchanged.Stop();

        _output.WriteLine($"CHECKPOINT-TIMING files={files} first={first.ElapsedMilliseconds}ms incremental={next.ElapsedMilliseconds}ms unchanged={unchanged.ElapsedMilliseconds}ms");
        Assert.Equal(files, initial.FileCount);
        Assert.Equal(files, incremental.FileCount);
        // The first snapshot hashes every file once; on the Windows CI runner it took about 70 s for these freshly
        // written files (about 3 s on macOS), so its bound only proves it finishes within SnapshotGitTimeout.
        // What every later turn pays is the incremental snapshot, which is held to a tight bound.
        Assert.True(first.Elapsed < TimeSpan.FromMinutes(4), $"first snapshot took {first.Elapsed}");
        Assert.True(next.Elapsed < TimeSpan.FromSeconds(10), $"incremental snapshot took {next.Elapsed}");
        Assert.True(unchanged.Elapsed < TimeSpan.FromSeconds(10), $"unchanged snapshot took {unchanged.Elapsed}");
    }

    [Fact]
    public async Task UpgradeFromSchemaVersion2_AddsTheCheckpointsTable_AndKeepsExistingData()
    {
        using var temp = new TempDatabase();
        var legacy = new SqliteConnectionFactory(temp.Path);
        Assert.Equal(2, new SchemaMigrator(legacy).MigrateTo(2));
        using (var conn = legacy.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO chat_sessions (id, workspace_path, title, active_mode_id, provider_id, model_id, created_at, updated_at) VALUES
                    ('s-old', '/home/dev/shop-api', 'Kept session', 'agent', NULL, NULL, '2026-01-01T00:00:00Z', '2026-01-03T00:00:00Z');
                INSERT INTO chat_messages (id, session_id, json_value, created_at) VALUES
                    ('m1', 's-old', '{"id":"m1","sessionId":"s-old","role":"user","content":"old message"}', '2026-01-01T00:00:00Z');
                INSERT INTO pending_diffs (id, workspace_path, relative_path, status, json_value, created_at) VALUES
                    ('d1', '/home/dev/shop-api', 'a.cs', 0, '{"id":"d1","workspacePath":"/home/dev/shop-api","relativePath":"a.cs","status":0}', '2026-01-01T00:00:00Z');
                """;
            cmd.ExecuteNonQuery();

            using var before = conn.CreateCommand();
            before.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'checkpoints';";
            Assert.Equal(0L, before.ExecuteScalar());
        }

        var db = SqliteConnectionFactory.CreateInitialized(temp.Path);

        using (var conn = db.OpenConnection())
        {
            Assert.True(SchemaMigrator.GetVersion(conn) >= 3);
            using var diffs = conn.CreateCommand();
            diffs.CommandText = "SELECT COUNT(*) FROM pending_diffs;";
            Assert.Equal(1L, diffs.ExecuteScalar());
        }
        var session = await new ChatSessionRepository(db).GetSessionAsync("s-old");
        Assert.Equal("Kept session", session!.Title);
        Assert.Equal("old message", Assert.Single(session.Messages).Content);

        var store = new EsCode.Infrastructure.Checkpoints.CheckpointRepository(db);
        var checkpoint = new Checkpoint
        {
            SessionId = "s-old",
            MessageId = "m1",
            CommitHash = new string('a', 40),
            FileCount = 3,
            Roots = [new CheckpointRoot { RootName = "shop-api", RootPath = "/home/dev/shop-api", CommitHash = new string('a', 40), FileCount = 3 }]
        };
        store.Insert(checkpoint);
        var loaded = Assert.Single(store.ListForSession("s-old"));
        Assert.Equal((checkpoint.Id, "m1", 3, "shop-api"), (loaded.Id, loaded.MessageId, loaded.FileCount, loaded.Roots[0].RootName));
        Assert.Equal(checkpoint.CreatedAtUtc, loaded.CreatedAtUtc);
    }
}
