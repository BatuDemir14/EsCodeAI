using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Persistence;

namespace EsCode.Infrastructure.Diff;

public sealed class DiffReviewService : IDiffReviewService
{
    private readonly SqliteConnectionFactory _storage;
    private readonly IWorkspaceService _workspaceService;
    private readonly IAuditRepository _auditRepository;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public DiffReviewService(
        SqliteConnectionFactory storage,
        IWorkspaceService workspaceService,
        IAuditRepository auditRepository)
    {
        _storage = storage;
        _workspaceService = workspaceService;
        _auditRepository = auditRepository;
    }

    public Task<PendingDiffChange> ProposeFileChangeAsync(
        string workspaceRoot,
        string relativePath,
        string newContent,
        bool applyToDiskWithCheckpoint,
        string? sessionId = null,
        CancellationToken ct = default)
    {
        var fullPath = _workspaceService.ValidateAndResolvePath(workspaceRoot, relativePath);
        var normalizedRel = Path.GetRelativePath(
            _workspaceService.ValidateAndResolvePath(workspaceRoot, "."),
            fullPath).Replace('\\', '/');
        return ProposeAsync(workspaceRoot, fullPath, normalizedRel, root: null, newContent, applyToDiskWithCheckpoint, sessionId, ct);
    }

    public Task<PendingDiffChange> ProposeFileChangeAsync(
        WorkspaceFileLocation location,
        string newContent,
        bool applyToDiskWithCheckpoint,
        string? sessionId = null,
        CancellationToken ct = default)
    {
        // Re-validate here so the boundary check does not depend on who built the location.
        var fullPath = _workspaceService.ValidateAndResolvePath(location.Root.Path, location.FullPath);
        var normalizedRel = Path.GetRelativePath(
            _workspaceService.ValidateAndResolvePath(location.Root.Path, "."),
            fullPath).Replace('\\', '/');
        return ProposeAsync(location.Root.Path, fullPath, normalizedRel, location, newContent, applyToDiskWithCheckpoint, sessionId, ct);
    }

    private async Task<PendingDiffChange> ProposeAsync(
        string workspaceRoot,
        string fullPath,
        string normalizedRel,
        WorkspaceFileLocation? root,
        string newContent,
        bool applyToDiskWithCheckpoint,
        string? sessionId,
        CancellationToken ct)
    {
        if (GitMetadataPath.IsGitMetadata(normalizedRel) || GitMetadataPath.ResolvesIntoGitMetadata(workspaceRoot, fullPath))
        {
            throw new UnauthorizedAccessException(GitMetadataPath.RefusalMessage);
        }

        bool exists = File.Exists(fullPath);
        string diskContent = exists ? await File.ReadAllTextAsync(fullPath, ct) : string.Empty;

        // Check if there is already an unaccepted Pending diff for this exact file in this workspace.
        // If so, preserve its original baseline so multi-step edits or consecutive Agent updates
        // show the full diff from the last accepted state and revert cleanly without hash conflict!
        var existingPending = (await GetDiffsAsync(workspaceRoot, DiffReviewStatus.Pending, ct))
            .FirstOrDefault(d => string.Equals(d.RelativePath, normalizedRel, StringComparison.OrdinalIgnoreCase));

        string baselineContent = existingPending is not null ? existingPending.OriginalContent : diskContent;
        bool isNewFile = existingPending is not null ? existingPending.IsNewFile : !exists;

        var unified = GenerateUnifiedDiff(normalizedRel, baselineContent, newContent, out int added, out int removed);
        var diff = new PendingDiffChange
        {
            Id = existingPending?.Id ?? Guid.NewGuid().ToString("N"),
            SessionId = sessionId ?? existingPending?.SessionId,
            WorkspacePath = workspaceRoot,
            WorkspaceId = root?.WorkspaceId ?? existingPending?.WorkspaceId,
            RootId = root?.Root.Id ?? existingPending?.RootId,
            RootName = root?.Root.Name ?? existingPending?.RootName,
            RelativePath = normalizedRel,
            IsNewFile = isNewFile,
            OriginalContent = baselineContent,
            ProposedContent = newContent,
            OriginalSha256 = _workspaceService.ComputeSha256(baselineContent),
            ProposedSha256 = _workspaceService.ComputeSha256(newContent),
            UnifiedDiff = unified,
            AddedLines = added,
            RemovedLines = removed,
            Status = DiffReviewStatus.Pending,
            CreatedAtUtc = DateTime.UtcNow
        };

        if (applyToDiskWithCheckpoint)
        {
            await _workspaceService.WriteFileDirectAsync(workspaceRoot, normalizedRel, newContent, ct);
        }

        SaveDiffRow(diff);
        await _auditRepository.LogAsync(new AuditLogEntry
        {
            Category = "DiffReview",
            Action = exists ? "ProposeModifyFile" : "ProposeCreateFile",
            ModeId = "agent",
            Allowed = true,
            Details = $"{normalizedRel} (+{added} / -{removed})"
        }, ct);

        return diff;
    }

    public Task<List<PendingDiffChange>> GetDiffsAsync(
        string? workspaceRoot = null,
        DiffReviewStatus? status = null,
        CancellationToken ct = default)
    {
        using var conn = _storage.OpenConnection();
        using var cmd = conn.CreateCommand();
        var clauses = new List<string>();
        if (!string.IsNullOrWhiteSpace(workspaceRoot))
        {
            clauses.Add("workspace_path = $ws");
            cmd.Parameters.AddWithValue("$ws", workspaceRoot);
        }
        if (status.HasValue)
        {
            clauses.Add("status = $st");
            cmd.Parameters.AddWithValue("$st", (int)status.Value);
        }

        var where = clauses.Count > 0 ? "WHERE " + string.Join(" AND ", clauses) : string.Empty;
        cmd.CommandText = $"SELECT json_value FROM pending_diffs {where} ORDER BY created_at DESC LIMIT 100;";

        using var reader = cmd.ExecuteReader();
        var list = new List<PendingDiffChange>();
        while (reader.Read())
        {
            var d = JsonSerializer.Deserialize<PendingDiffChange>(reader.GetString(0), JsonOpts);
            if (d is not null) list.Add(d);
        }
        return Task.FromResult(list);
    }

    public async Task<PendingDiffChange> AcceptDiffAsync(string diffId, CancellationToken ct = default)
    {
        var diff = GetDiffById(diffId) ?? throw new KeyNotFoundException($"Diff '{diffId}' not found.");
        if (diff.Status != DiffReviewStatus.Pending)
        {
            return diff;
        }

        if (GitMetadataPath.IsGitMetadata(diff.RelativePath)) throw new UnauthorizedAccessException(GitMetadataPath.RefusalMessage);
        var fullPath = _workspaceService.ValidateAndResolvePath(diff.WorkspacePath, diff.RelativePath);
        if (GitMetadataPath.ResolvesIntoGitMetadata(diff.WorkspacePath, fullPath)) throw new UnauthorizedAccessException(GitMetadataPath.RefusalMessage);
        if (File.Exists(fullPath))
        {
            var currentDisk = await File.ReadAllTextAsync(fullPath, ct);
            var diskHash = _workspaceService.ComputeSha256(currentDisk);

            // Stale-content guard: disk must match either OriginalSha256 (unapplied) or ProposedSha256 (checkpoint-applied)
            if (diskHash != diff.OriginalSha256 && diskHash != diff.ProposedSha256)
            {
                diff.Status = DiffReviewStatus.Conflict;
                SaveDiffRow(diff);
                throw new InvalidOperationException(
                    $"Stale diff detected for '{diff.RelativePath}': file was modified externally since proposal.");
            }
        }

        await _workspaceService.WriteFileDirectAsync(diff.WorkspacePath, diff.RelativePath, diff.ProposedContent, ct);
        diff.Status = DiffReviewStatus.Accepted;
        SaveDiffRow(diff);

        await _auditRepository.LogAsync(new AuditLogEntry
        {
            Category = "DiffReview",
            Action = "AcceptDiff",
            Allowed = true,
            Details = diff.RelativePath
        }, ct);

        return diff;
    }

    public async Task<PendingDiffChange> RejectDiffAsync(string diffId, CancellationToken ct = default)
    {
        var diff = GetDiffById(diffId) ?? throw new KeyNotFoundException($"Diff '{diffId}' not found.");
        if (diff.Status != DiffReviewStatus.Pending)
        {
            return diff;
        }

        if (GitMetadataPath.IsGitMetadata(diff.RelativePath)) throw new UnauthorizedAccessException(GitMetadataPath.RefusalMessage);
        var fullPath = _workspaceService.ValidateAndResolvePath(diff.WorkspacePath, diff.RelativePath);
        if (GitMetadataPath.ResolvesIntoGitMetadata(diff.WorkspacePath, fullPath)) throw new UnauthorizedAccessException(GitMetadataPath.RefusalMessage);
        if (File.Exists(fullPath))
        {
            var currentDisk = await File.ReadAllTextAsync(fullPath, ct);
            var diskHash = _workspaceService.ComputeSha256(currentDisk);

            if (diskHash != diff.ProposedSha256 && diskHash != diff.OriginalSha256)
            {
                diff.Status = DiffReviewStatus.Conflict;
                SaveDiffRow(diff);
                throw new InvalidOperationException(
                    $"Cannot auto-revert '{diff.RelativePath}': file has newer manual changes on disk.");
            }

            if (diff.IsNewFile)
            {
                await _workspaceService.DeletePathAsync(diff.WorkspacePath, diff.RelativePath, ct);
            }
            else
            {
                await _workspaceService.WriteFileDirectAsync(diff.WorkspacePath, diff.RelativePath, diff.OriginalContent, ct);
            }
        }

        diff.Status = DiffReviewStatus.Rejected;
        SaveDiffRow(diff);

        await _auditRepository.LogAsync(new AuditLogEntry
        {
            Category = "DiffReview",
            Action = "RejectAndRevertDiff",
            Allowed = true,
            Details = diff.RelativePath
        }, ct);

        return diff;
    }

    public async Task<int> AcceptAllAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var pending = await GetDiffsAsync(workspaceRoot, DiffReviewStatus.Pending, ct);
        int count = 0;
        foreach (var d in pending)
        {
            await AcceptDiffAsync(d.Id, ct);
            count++;
        }
        return count;
    }

    public async Task<int> RejectAllAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var pending = await GetDiffsAsync(workspaceRoot, DiffReviewStatus.Pending, ct);
        // Revert in reverse chronological order so multi-step edits roll back cleanly!
        int count = 0;
        foreach (var d in pending.OrderByDescending(x => x.CreatedAtUtc))
        {
            await RejectDiffAsync(d.Id, ct);
            count++;
        }
        return count;
    }

    public string GenerateUnifiedDiff(string relativePath, string originalContent, string newContent, out int added, out int removed)
    {
        var oldLines = (originalContent ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        var newLines = (newContent ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        if (string.IsNullOrEmpty(originalContent)) oldLines = Array.Empty<string>();
        if (string.IsNullOrEmpty(newContent)) newLines = Array.Empty<string>();

        var sb = new StringBuilder();
        sb.AppendLine($"--- a/{relativePath}");
        sb.AppendLine($"+++ b/{relativePath}");

        added = 0;
        removed = 0;

        // Fast LCS diff for reasonable sizes, line comparison fallback for huge files
        if (oldLines.Length * (long)newLines.Length <= 2_500_000)
        {
            int m = oldLines.Length;
            int n = newLines.Length;
            var dp = new int[m + 1, n + 1];
            for (int i = m - 1; i >= 0; i--)
            {
                for (int j = n - 1; j >= 0; j--)
                {
                    dp[i, j] = oldLines[i] == newLines[j]
                        ? dp[i + 1, j + 1] + 1
                        : Math.Max(dp[i + 1, j], dp[i, j + 1]);
                }
            }

            int x = 0, y = 0;
            while (x < m && y < n)
            {
                if (oldLines[x] == newLines[y])
                {
                    sb.AppendLine(" " + oldLines[x]);
                    x++;
                    y++;
                }
                else if (dp[x + 1, y] >= dp[x, y + 1])
                {
                    sb.AppendLine("-" + oldLines[x]);
                    removed++;
                    x++;
                }
                else
                {
                    sb.AppendLine("+" + newLines[y]);
                    added++;
                    y++;
                }
            }
            while (x < m)
            {
                sb.AppendLine("-" + oldLines[x++]);
                removed++;
            }
            while (y < n)
            {
                sb.AppendLine("+" + newLines[y++]);
                added++;
            }
        }
        else
        {
            foreach (var l in oldLines) { sb.AppendLine("-" + l); removed++; }
            foreach (var l in newLines) { sb.AppendLine("+" + l); added++; }
        }

        return sb.ToString();
    }

    private PendingDiffChange? GetDiffById(string id)
    {
        using var conn = _storage.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM pending_diffs WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        var raw = cmd.ExecuteScalar() as string;
        return string.IsNullOrWhiteSpace(raw) ? null : JsonSerializer.Deserialize<PendingDiffChange>(raw, JsonOpts);
    }

    private void SaveDiffRow(PendingDiffChange diff)
    {
        using var conn = _storage.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO pending_diffs (id, workspace_path, relative_path, status, json_value, created_at)
            VALUES ($id, $ws, $rel, $st, $json, $created)
            ON CONFLICT(id) DO UPDATE SET status = $st, json_value = $json;
            """;
        cmd.Parameters.AddWithValue("$id", diff.Id);
        cmd.Parameters.AddWithValue("$ws", diff.WorkspacePath);
        cmd.Parameters.AddWithValue("$rel", diff.RelativePath);
        cmd.Parameters.AddWithValue("$st", (int)diff.Status);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(diff, JsonOpts));
        cmd.Parameters.AddWithValue("$created", diff.CreatedAtUtc.ToString("O"));
        cmd.ExecuteNonQuery();
    }
}
