using System.Text.Json;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Checkpoints;

/// <summary>Checkpoint records (table <c>checkpoints</c>); the snapshot data itself is in the shadow repositories.</summary>
public sealed class CheckpointRepository
{
    private const string Columns = "id, session_id, message_id, workspace_id, kind, commit_hash, created_at, file_count, roots_json";

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly SqliteConnectionFactory _db;

    public CheckpointRepository(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public void Insert(Checkpoint checkpoint)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            INSERT INTO checkpoints ({Columns})
            VALUES ($id, $sid, $mid, $wid, $kind, $commit, $created, $count, $roots);
            """;
        cmd.Parameters.AddWithValue("$id", checkpoint.Id);
        cmd.Parameters.AddWithValue("$sid", checkpoint.SessionId);
        cmd.Parameters.AddWithValue("$mid", checkpoint.MessageId);
        cmd.Parameters.AddWithValue("$wid", (object?)checkpoint.WorkspaceId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$kind", checkpoint.Kind);
        cmd.Parameters.AddWithValue("$commit", checkpoint.CommitHash);
        cmd.Parameters.AddWithValue("$created", checkpoint.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$count", checkpoint.FileCount);
        cmd.Parameters.AddWithValue("$roots", JsonSerializer.Serialize(checkpoint.Roots, JsonOpts));
        cmd.ExecuteNonQuery();
    }

    public Checkpoint? Get(string checkpointId) =>
        Query("WHERE id = $p", checkpointId).FirstOrDefault();

    public List<Checkpoint> ListForSession(string sessionId) =>
        Query("WHERE session_id = $p ORDER BY created_at ASC", sessionId);

    public List<Checkpoint> ListOlderThan(DateTime utc) =>
        Query("WHERE created_at < $p ORDER BY created_at ASC", utc.ToString("O"));

    public void Delete(IEnumerable<string> checkpointIds)
    {
        using var conn = _db.OpenConnection();
        using var tx = conn.BeginTransaction();
        foreach (var id in checkpointIds)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM checkpoints WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private List<Checkpoint> Query(string where, string parameter)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM checkpoints {where};";
        cmd.Parameters.AddWithValue("$p", parameter);
        using var reader = cmd.ExecuteReader();
        var list = new List<Checkpoint>();
        while (reader.Read())
        {
            list.Add(Read(reader));
        }
        return list;
    }

    private static Checkpoint Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        SessionId = reader.GetString(1),
        MessageId = reader.GetString(2),
        WorkspaceId = reader.IsDBNull(3) ? null : reader.GetString(3),
        Kind = reader.GetString(4),
        CommitHash = reader.GetString(5),
        CreatedAtUtc = DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime(),
        FileCount = reader.GetInt32(7),
        Roots = JsonSerializer.Deserialize<List<CheckpointRoot>>(reader.GetString(8), JsonOpts) ?? new()
    };
}
