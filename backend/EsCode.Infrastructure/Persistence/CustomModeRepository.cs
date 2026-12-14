using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Persistence for user-defined agent modes (custom_modes); consumed by ModePolicyService.</summary>
public sealed class CustomModeRepository
{
    private readonly SqliteConnectionFactory _db;

    public CustomModeRepository(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public Task<List<ModeProfile>> LoadCustomModesAsync(CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM custom_modes;";
        using var reader = cmd.ExecuteReader();
        var list = new List<ModeProfile>();
        while (reader.Read())
        {
            var m = JsonSerializer.Deserialize<ModeProfile>(reader.GetString(0), SqliteJson.Options);
            if (m is not null) list.Add(m);
        }
        return Task.FromResult(list);
    }

    public Task SaveCustomModeRowAsync(ModeProfile mode, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        SqliteJson.UpsertRow(conn, "custom_modes", mode.Id, mode, hasTimestamp: false);
        return Task.CompletedTask;
    }

    public Task DeleteCustomModeRowAsync(string modeId, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM custom_modes WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", modeId);
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }
}
