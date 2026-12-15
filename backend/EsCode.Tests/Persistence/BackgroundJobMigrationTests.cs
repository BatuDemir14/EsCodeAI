using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Persistence;

namespace EsCode.Tests.Persistence;

/// <summary>Migration 5 (issue #18): the isolation column, existing jobs kept, worktree jobs always loaded.</summary>
public sealed class BackgroundJobMigrationTests
{
    [Fact]
    public void UpgradingFromVersion4_KeepsExistingJobs_AsNotIsolated()
    {
        using var temp = new TempDatabase();
        var db = new SqliteConnectionFactory(temp.Path);
        Assert.Equal(4, new SchemaMigrator(db).MigrateTo(4));
        using (var conn = db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO agent_jobs (id, started_at, json_value)
                VALUES ('eski', '2026-01-01T00:00:00.0000000Z', '{"id":"eski","name":"Eski iş","status":4,"logs":["satır"],"modifiedFiles":["a.cs"],"startedAtUtc":"2026-01-01T00:00:00Z"}');
                """;
            cmd.ExecuteNonQuery();
        }

        Assert.Equal(5, new SchemaMigrator(db).MigrateTo(5));

        using (var conn = db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT isolation FROM agent_jobs WHERE id = 'eski';";
            Assert.Equal("none", cmd.ExecuteScalar());
        }
        var job = Assert.Single(new AgentJobRepository(db).LoadRecentJobs());
        Assert.Equal(("Eski iş", AgentTaskStatus.Completed, JobIsolationMode.None), (job.Name, job.Status, job.Isolation));
        Assert.Equal(["satır"], job.Logs);
        Assert.Equal(["a.cs"], job.ModifiedFiles);
    }

    [Fact]
    public void WorktreeJobs_AreLoadedHoweverOld_AndBecomeInterruptedAfterARestart()
    {
        using var temp = new TempDatabase();
        var repository = new AgentJobRepository(temp.CreateInitialized());
        var old = new AgentJob
        {
            Name = "eski arka plan işi",
            Isolation = JobIsolationMode.Worktree,
            Status = AgentTaskStatus.Running,
            StartedAtUtc = DateTime.UtcNow.AddDays(-30),
            PendingApproval = new AgentJobApproval { ApprovalId = "a1" }
        };
        repository.UpsertJob(old);
        for (int i = 0; i < 60; i++)
        {
            repository.UpsertJob(new AgentJob { Name = "sohbet " + i, Status = AgentTaskStatus.Running });
        }

        var loaded = repository.LoadRecentJobs(50);

        Assert.Equal(51, loaded.Count);
        var reloaded = Assert.Single(loaded, j => j.Id == old.Id);
        Assert.Equal(AgentTaskStatus.Interrupted, reloaded.Status);
        Assert.Null(reloaded.PendingApproval);
        Assert.All(loaded.Where(j => j.Id != old.Id), j => Assert.Equal(AgentTaskStatus.Paused, j.Status));
    }
}
