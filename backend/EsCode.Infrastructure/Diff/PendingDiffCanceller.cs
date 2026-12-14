using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Persistence;

namespace EsCode.Infrastructure.Diff;

/// <summary>Works on the same <c>pending_diffs</c> rows as <see cref="DiffReviewService"/>, but never writes to disk.</summary>
public sealed class PendingDiffCanceller : IPendingDiffCanceller
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private readonly SqliteConnectionFactory _storage;
    private readonly IAuditRepository _auditRepository;

    public PendingDiffCanceller(SqliteConnectionFactory storage, IAuditRepository auditRepository)
    {
        _storage = storage;
        _auditRepository = auditRepository;
    }

    public Task<List<PendingDiffChange>> GetPendingSinceAsync(
        IReadOnlyCollection<string> workspaceRoots,
        DateTime sinceUtc,
        CancellationToken ct = default)
    {
        var roots = workspaceRoots.Select(Normalize).ToHashSet(PathComparer);
        using var conn = _storage.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM pending_diffs WHERE status = $st ORDER BY created_at ASC;";
        cmd.Parameters.AddWithValue("$st", (int)DiffReviewStatus.Pending);

        var list = new List<PendingDiffChange>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var diff = JsonSerializer.Deserialize<PendingDiffChange>(reader.GetString(0), JsonOpts);
            if (diff is null || diff.Status != DiffReviewStatus.Pending) continue;
            if (diff.CreatedAtUtc.ToUniversalTime() < sinceUtc) continue;
            if (roots.Contains(Normalize(diff.WorkspacePath))) list.Add(diff);
        }
        return Task.FromResult(list);
    }

    public async Task<List<PendingDiffChange>> CancelPendingSinceAsync(
        IReadOnlyCollection<string> workspaceRoots,
        DateTime sinceUtc,
        CancellationToken ct = default)
    {
        var stale = await GetPendingSinceAsync(workspaceRoots, sinceUtc, ct);
        if (stale.Count == 0) return stale;

        using (var conn = _storage.OpenConnection())
        using (var tx = conn.BeginTransaction())
        {
            foreach (var diff in stale)
            {
                diff.Status = DiffReviewStatus.Rejected;
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE pending_diffs SET status = $st, json_value = $json WHERE id = $id AND status = $pending;";
                cmd.Parameters.AddWithValue("$id", diff.Id);
                cmd.Parameters.AddWithValue("$st", (int)DiffReviewStatus.Rejected);
                cmd.Parameters.AddWithValue("$pending", (int)DiffReviewStatus.Pending);
                cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(diff, JsonOpts));
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }

        await _auditRepository.LogAsync(new AuditLogEntry
        {
            Category = "DiffReview",
            Action = "CancelledByCheckpointRestore",
            Allowed = true,
            Details = $"{stale.Count} pending diff(s): {string.Join(", ", stale.Take(20).Select(d => d.RelativePath))}"
        }, CancellationToken.None);

        return stale;
    }

    private static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
