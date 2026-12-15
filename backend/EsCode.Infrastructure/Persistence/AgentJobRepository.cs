using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>
/// Agent job summaries (agent_jobs). Worktree jobs (column <c>isolation</c>, migration 5) are always loaded, however
/// old, because each owns a worktree and a branch in a user's repository until the user decides about it.
/// </summary>
public sealed class AgentJobRepository : IAgentJobRepository
{
    public const string IsolationNone = "none";
    public const string IsolationWorktree = "worktree";

    private readonly SqliteConnectionFactory _db;

    public AgentJobRepository(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public List<AgentJob> LoadRecentJobs(int limit = 50)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT json_value FROM (SELECT json_value, started_at FROM agent_jobs ORDER BY started_at DESC LIMIT $lim)
            UNION
            SELECT json_value FROM agent_jobs WHERE isolation = $worktree;
            """;
        cmd.Parameters.AddWithValue("$lim", limit);
        cmd.Parameters.AddWithValue("$worktree", IsolationWorktree);
        using var reader = cmd.ExecuteReader();
        var list = new List<AgentJob>();
        while (reader.Read())
        {
            var job = JsonSerializer.Deserialize<AgentJob>(reader.GetString(0), SqliteJson.Options);
            if (job is null) continue;
            RecoverAfterRestart(job);
            list.Add(job);
        }
        return list.OrderByDescending(j => j.StartedAtUtc).ToList();
    }

    public void UpsertJob(AgentJob job)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO agent_jobs (id, started_at, json_value, isolation)
            VALUES ($id, $started, $json, $isolation)
            ON CONFLICT(id) DO UPDATE SET
                started_at = $started,
                json_value = $json,
                isolation = $isolation;
            """;
        cmd.Parameters.AddWithValue("$id", job.Id);
        cmd.Parameters.AddWithValue("$started", job.StartedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(job, SqliteJson.Options));
        cmd.Parameters.AddWithValue("$isolation", job.Isolation == JobIsolationMode.Worktree ? IsolationWorktree : IsolationNone);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// A job that was still active when the API stopped cannot continue: a chat job becomes Paused, a worktree job
    /// Interrupted (its worktree is kept for review). A pending question can no longer be answered.
    /// </summary>
    private static void RecoverAfterRestart(AgentJob job)
    {
        if (job.Status is not (AgentTaskStatus.Running or AgentTaskStatus.Pending or AgentTaskStatus.WaitingForApproval or AgentTaskStatus.Queued))
        {
            return;
        }

        job.PendingApproval = null;
        if (job.Isolation == JobIsolationMode.Worktree)
        {
            job.Status = AgentTaskStatus.Interrupted;
            job.CompletedAtUtc ??= DateTime.UtcNow;
            job.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Uygulama yeniden başladığı için iş yarıda kaldı; çalışma kopyası inceleme için korundu.");
        }
        else
        {
            job.Status = AgentTaskStatus.Paused;
            job.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Paused automatically after API restart.");
        }
    }
}
