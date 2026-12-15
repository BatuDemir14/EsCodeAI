using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Checkpoints;

/// <summary>Takes, lists and removes checkpoints; restore and preview are delegated to <see cref="CheckpointRestorer"/>.</summary>
public sealed class CheckpointService : ICheckpointService
{
    public const string SnapshotFailedNotice = "Bu tur için geri dönüş noktası alınamadı; tur geri dönüş noktası olmadan devam ediyor.";

    private readonly CheckpointStoreOptions _options;
    private readonly ShadowGitRunner _git;
    private readonly ShadowRepositoryFactory _repositories;
    private readonly CheckpointRepository _store;
    private readonly CheckpointRestorer _restorer;
    private readonly CheckpointCleaner _cleaner;
    private readonly IChatRepository _chatRepository;
    private readonly IAuditRepository _auditRepository;
    private readonly object _sync = new();
    private bool _unavailableNoticeShown;
    private DateTime _lastPruneUtc = DateTime.MinValue;

    public CheckpointService(
        CheckpointStoreOptions options,
        ShadowGitRunner git,
        ShadowRepositoryFactory repositories,
        CheckpointRepository store,
        CheckpointRestorer restorer,
        IChatRepository chatRepository,
        IAuditRepository auditRepository,
        CheckpointCleaner cleaner)
    {
        _cleaner = cleaner;
        _options = options;
        _git = git;
        _repositories = repositories;
        _store = store;
        _restorer = restorer;
        _chatRepository = chatRepository;
        _auditRepository = auditRepository;
    }

    public async Task<CheckpointCaptureResult> CaptureForTurnAsync(
        string sessionId,
        string messageId,
        Domain.Entities.Workspace workspace,
        CancellationToken ct = default)
    {
        var roots = workspace.Roots.Where(r => !string.IsNullOrWhiteSpace(r.Path)).ToList();
        if (!_options.Enabled || roots.Count == 0) return new CheckpointCaptureResult();

        try
        {
            if (await _git.GetUnavailableReasonAsync(ct) is { } unavailable)
            {
                // Said once per run of the app, not on every message.
                lock (_sync)
                {
                    if (_unavailableNoticeShown) return new CheckpointCaptureResult();
                    _unavailableNoticeShown = true;
                }
                return new CheckpointCaptureResult(Notice: unavailable);
            }

            // Every root or none: a checkpoint that silently covers only some folders would restore only those.
            var opened = new List<(WorkspaceRoot Root, ShadowRepository Repository)>();
            foreach (var root in roots)
            {
                var repository = _repositories.TryOpen(root.Path, out var reason);
                if (repository is null)
                {
                    await LogAsync("SnapshotSkipped", false, $"session={sessionId} root={root.Name}: {reason}");
                    return new CheckpointCaptureResult(Notice: $"Geri dönüş noktası alınmadı: {reason}.");
                }
                opened.Add((root, repository));
            }

            var checkpoint = new Checkpoint
            {
                SessionId = sessionId,
                MessageId = messageId,
                // The stored workspace the session is bound to; a folder opened without one has none.
                WorkspaceId = (await _chatRepository.GetSessionAsync(sessionId, ct))?.WorkspaceId,
                Kind = Checkpoint.TurnKind
            };

            using (await _repositories.LockAsync(opened.Select(o => o.Repository), ct))
            {
                foreach (var (root, repository) in opened)
                {
                    var snapshot = await repository.SnapshotAsync(ct);
                    await repository.SetRefAsync(checkpoint.Id, snapshot.CommitHash, ct);
                    checkpoint.Roots.Add(new CheckpointRoot
                    {
                        RootId = root.Id,
                        RootName = root.Name,
                        RootPath = root.Path,
                        CommitHash = snapshot.CommitHash,
                        FileCount = snapshot.FileCount
                    });
                }
            }

            checkpoint.CommitHash = checkpoint.Roots[0].CommitHash;
            checkpoint.FileCount = checkpoint.Roots.Sum(r => r.FileCount);
            checkpoint.CreatedAtUtc = DateTime.UtcNow;
            _store.Insert(checkpoint);

            await PruneIfDueAsync(ct);
            return new CheckpointCaptureResult(checkpoint);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The user stopped the turn while the snapshot ran: no checkpoint, and the turn ends as cancelled
            // through its normal path instead of with an exception.
            return new CheckpointCaptureResult();
        }
        catch (Exception ex)
        {
            // A snapshot must never fail the turn.
            await LogAsync("SnapshotFailed", false, $"session={sessionId}: {ex.Message}");
            return new CheckpointCaptureResult(Notice: SnapshotFailedNotice);
        }
    }

    public async Task<CheckpointListResult?> ListAsync(string sessionId, CancellationToken ct = default)
    {
        if (await _chatRepository.GetSessionAsync(sessionId, ct) is null) return null;
        var reason = await _git.GetUnavailableReasonAsync(ct);
        return new CheckpointListResult(reason is null, reason, _store.ListForSession(sessionId));
    }

    public Task<CheckpointPreviewResult> PreviewAsync(string sessionId, string checkpointId, CancellationToken ct = default) =>
        _restorer.PreviewAsync(sessionId, checkpointId, ct);

    public Task<CheckpointRestoreResult> RestoreAsync(string sessionId, string checkpointId, bool restoreChat, CancellationToken ct = default) =>
        _restorer.RestoreAsync(sessionId, checkpointId, restoreChat, ct);

    public Task DeleteForSessionAsync(string sessionId, CancellationToken ct = default) =>
        _cleaner.RemoveAsync(_store.ListForSession(sessionId), collectGarbage: true, locksHeld: false, ct);

    public async Task<int> PruneAsync(DateTime olderThanUtc, CancellationToken ct = default)
    {
        var expired = _store.ListOlderThan(olderThanUtc);
        await _cleaner.RemoveAsync(expired, collectGarbage: true, locksHeld: false, ct);
        return expired.Count;
    }

    private async Task PruneIfDueAsync(CancellationToken ct)
    {
        lock (_sync)
        {
            if (DateTime.UtcNow - _lastPruneUtc < _options.PruneInterval) return;
            _lastPruneUtc = DateTime.UtcNow;
        }

        try
        {
            int removed = await PruneAsync(DateTime.UtcNow - _options.Retention, ct);
            if (removed > 0) await LogAsync("Pruned", true, $"{removed} checkpoint(s) older than {_options.Retention.TotalDays:0} days");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await LogAsync("PruneFailed", false, ex.Message);
        }
    }

    private async Task LogAsync(string action, bool allowed, string details)
    {
        try
        {
            await _auditRepository.LogAsync(
                new AuditLogEntry { Category = "Checkpoint", Action = action, Allowed = allowed, Details = details },
                CancellationToken.None);
        }
        catch
        {
            // Logging must never fail a turn.
        }
    }
}
