using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Agent job summaries (agent_jobs).</summary>
public sealed class AgentJobRepository : IAgentJobRepository
{
    private readonly SqliteConnectionFactory _db;

    public AgentJobRepository(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public List<AgentJob> LoadRecentJobs(int limit = 50)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM agent_jobs ORDER BY started_at DESC LIMIT $lim;";
        cmd.Parameters.AddWithValue("$lim", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<AgentJob>();
        while (reader.Read())
        {
            var job = JsonSerializer.Deserialize<AgentJob>(reader.GetString(0), SqliteJson.Options);
            if (job is not null)
            {
                // Recover interrupted jobs across API restarts into Paused instead of stale Running
                if (job.Status is AgentTaskStatus.Running or AgentTaskStatus.Pending or AgentTaskStatus.WaitingForApproval)
                {
                    job.Status = AgentTaskStatus.Paused;
                    job.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Paused automatically after API restart.");
                }
                list.Add(job);
            }
        }
        return list;
    }

    public void UpsertJob(AgentJob job)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO agent_jobs (id, started_at, json_value)
            VALUES ($id, $started, $json)
            ON CONFLICT(id) DO UPDATE SET
                started_at = $started,
                json_value = $json;
            """;
        cmd.Parameters.AddWithValue("$id", job.Id);
        cmd.Parameters.AddWithValue("$started", job.StartedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(job, SqliteJson.Options));
        cmd.ExecuteNonQuery();
    }
}
