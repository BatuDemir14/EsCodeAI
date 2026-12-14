using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Checkpoints;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Checkpoints;

/// <summary>Previews and performs a restore to a checkpoint, across every root of its workspace.</summary>
public sealed class CheckpointRestorer
{
    public const string BusyMessage = "Bu sohbette veya klasörlerinde bir ajan turu çalışıyor; bitince tekrar deneyin.";
    public const string NotFoundMessage = "Geri dönüş noktası bulunamadı ya da bu sohbete/çalışma alanına ait değil.";
    public const string DataMissingMessage = "Bu geri dönüş noktasının verisi artık yok.";

    private readonly CheckpointStoreOptions _options;
    private readonly ShadowGitRunner _git;
    private readonly ShadowRepositoryFactory _repositories;
    private readonly CheckpointRepository _store;
    private readonly IChatRepository _chatRepository;
    private readonly IWorkspaceRepository _workspaceRepository;
    private readonly IPendingDiffCanceller _diffCanceller;
    private readonly ISessionTurnTracker _turnTracker;
    private readonly IAuditRepository _auditRepository;
    private int _restoreRunning;

    public CheckpointRestorer(
        CheckpointStoreOptions options,
        ShadowGitRunner git,
        ShadowRepositoryFactory repositories,
        CheckpointRepository store,
        IChatRepository chatRepository,
        IWorkspaceRepository workspaceRepository,
        IPendingDiffCanceller diffCanceller,
        ISessionTurnTracker turnTracker,
        IAuditRepository auditRepository)
    {
        _options = options;
        _git = git;
        _repositories = repositories;
        _store = store;
        _chatRepository = chatRepository;
        _workspaceRepository = workspaceRepository;
        _diffCanceller = diffCanceller;
        _turnTracker = turnTracker;
        _auditRepository = auditRepository;
    }

    public async Task<CheckpointPreviewResult> PreviewAsync(string sessionId, string checkpointId, CancellationToken ct)
    {
        var (target, status, message) = await ResolveAsync(sessionId, checkpointId, ct);
        if (target is null) return new CheckpointPreviewResult(status, Message: message);

        var staging = NewStagingDirectory(target);
        try
        {
            using var held = await _repositories.LockAsync(target.Roots.Select(r => r.Repository), ct);
            var plans = await PlanAsync(target, staging, ct);
            var rewind = ChatRewindPlanner.Plan(target.Session.Messages, target.Checkpoint.MessageId, target.Checkpoint.CreatedAtUtc);
            var staleDiffs = await _diffCanceller.GetPendingSinceAsync(DiffRoots(target), target.Checkpoint.CreatedAtUtc, ct);
            bool chat = target.Checkpoint.Kind == Checkpoint.TurnKind;
            return new CheckpointPreviewResult(CheckpointOutcome.Ok, new CheckpointPreview(
                target.Checkpoint,
                plans.Select(p => p.ToChanges()).ToList(),
                chat ? rewind.Deleted.Count : 0,
                staleDiffs.Count,
                chat));
        }
        catch (Exception ex) when (ex is ShadowGitException or IOException or UnauthorizedAccessException)
        {
            return new CheckpointPreviewResult(CheckpointOutcome.Failed, Message: ex.Message);
        }
        finally
        {
            DeleteDirectory(staging);
        }
    }

    public async Task<CheckpointRestoreResult> RestoreAsync(string sessionId, string checkpointId, bool restoreChat, CancellationToken ct)
    {
        var (target, status, message) = await ResolveAsync(sessionId, checkpointId, ct);
        if (target is null) return new CheckpointRestoreResult(status, message);

        if (_turnTracker.IsRunning(sessionId, target.Checkpoint.Roots.Select(r => r.RootPath)) || Interlocked.CompareExchange(ref _restoreRunning, 1, 0) != 0)
        {
            return new CheckpointRestoreResult(CheckpointOutcome.Busy, BusyMessage);
        }

        var staging = NewStagingDirectory(target);
        try
        {
            using var held = await _repositories.LockAsync(target.Roots.Select(r => r.Repository), ct);

            // 1. Snapshot "now", plan from the real diff, and fetch every file to write before touching the workspace.
            List<RootRestorePlan> plans;
            var staged = new List<(RootRestorePlan Plan, string Files, Dictionary<string, string> Links)>();
            Checkpoint? undo = null;
            try
            {
                plans = await PlanAsync(target, staging, ct);
                foreach (var plan in plans)
                {
                    staged.Add(await StageAsync(plan, staging, ct));
                }

                if (plans.Any(p => p.Files.Count > 0))
                {
                    undo = await SaveUndoCheckpointAsync(target, plans, ct);
                }
            }
            catch (Exception ex) when (ex is ShadowGitException or IOException or UnauthorizedAccessException)
            {
                return new CheckpointRestoreResult(CheckpointOutcome.Failed, $"Geri yükleme başlatılamadı, hiçbir dosya değişmedi: {ex.Message}");
            }

            // 2. Apply. From here on cancellation is ignored: stopping halfway is worse than finishing.
            try
            {
                foreach (var (plan, files, links) in staged)
                {
                    RestoreApplier.Apply(plan, files, links, _options.BeforeApplyFile);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or KeyNotFoundException)
            {
                return await RollBackAsync(target, plans, undo, staging, ex);
            }

            // 3. Records that describe the reverted files.
            var cancelled = await _diffCanceller.CancelPendingSinceAsync(DiffRoots(target), target.Checkpoint.CreatedAtUtc, CancellationToken.None);
            var rewind = ChatRewindPlan.Empty;
            if (restoreChat && target.Checkpoint.Kind == Checkpoint.TurnKind)
            {
                rewind = await RewindChatAsync(target);
            }

            await LogAsync("Restored", true,
                $"session={sessionId} checkpoint={checkpointId} files={plans.Sum(p => p.Files.Count)} chat={rewind.Deleted.Count} diffs={cancelled.Count}");

            return new CheckpointRestoreResult(
                CheckpointOutcome.Ok,
                Roots: plans.Select(p => p.ToChanges()).ToList(),
                UndoCheckpointId: undo?.Id,
                DeletedMessageIds: rewind.Deleted.Select(m => m.Id).ToList(),
                ReactivatedMessageIds: rewind.Reactivated.Select(m => m.Id).ToList(),
                RestoredPrompt: rewind.RestoredPrompt,
                CancelledDiffIds: cancelled.Select(d => d.Id).ToList());
        }
        finally
        {
            DeleteDirectory(staging);
            Interlocked.Exchange(ref _restoreRunning, 0);
        }
    }

    /// <summary>Deletes checkpoint records and the refs that keep their snapshots alive.</summary>
    public async Task RemoveAsync(IReadOnlyCollection<Checkpoint> checkpoints, bool collectGarbage, CancellationToken ct)
    {
        if (checkpoints.Count == 0) return;
        _store.Delete(checkpoints.Select(c => c.Id));

        var touched = new Dictionary<string, ShadowRepository>(StringComparer.Ordinal);
        foreach (var checkpoint in checkpoints)
        {
            foreach (var root in checkpoint.Roots)
            {
                if (_repositories.TryOpen(root.RootPath, out _) is not { } repository) continue;
                try
                {
                    using var held = await _repositories.LockAsync([repository], ct);
                    await repository.DeleteRefAsync(checkpoint.Id, ct);
                    touched[repository.Key] = repository;
                }
                catch (ShadowGitException)
                {
                    // The record is gone; a leftover ref only costs disk space until the next collection.
                }
            }
        }

        if (!collectGarbage) return;
        foreach (var repository in touched.Values)
        {
            try
            {
                using var held = await _repositories.LockAsync([repository], ct);
                await repository.CollectGarbageAsync(ct);
            }
            catch (ShadowGitException)
            {
                // Retried on the next prune.
            }
        }
    }

    /// <summary>
    /// Loads the session and checkpoint and checks the binding: the checkpoint must belong to this session, and
    /// every folder it covers must still be a root of the session's workspace.
    /// </summary>
    private async Task<(RestoreTarget? Target, CheckpointOutcome Status, string? Message)> ResolveAsync(
        string sessionId, string checkpointId, CancellationToken ct)
    {
        var session = await _chatRepository.GetSessionAsync(sessionId, ct);
        var checkpoint = session is null ? null : _store.Get(checkpointId);
        if (session is null || checkpoint is null || checkpoint.Roots.Count == 0 ||
            !string.Equals(checkpoint.SessionId, session.Id, StringComparison.Ordinal))
        {
            return (null, CheckpointOutcome.NotFound, NotFoundMessage);
        }

        if (checkpoint.WorkspaceId is not null && session.WorkspaceId is not null &&
            !string.Equals(checkpoint.WorkspaceId, session.WorkspaceId, StringComparison.Ordinal))
        {
            return (null, CheckpointOutcome.NotFound, NotFoundMessage);
        }

        var sessionRoots = new List<string>();
        if (!string.IsNullOrWhiteSpace(session.WorkspaceId) && await _workspaceRepository.GetAsync(session.WorkspaceId, ct) is { } workspace)
        {
            sessionRoots.AddRange(workspace.Roots.Select(r => r.Path));
        }
        else if (!string.IsNullOrWhiteSpace(session.WorkspacePath))
        {
            sessionRoots.Add(session.WorkspacePath);
        }
        var allowed = sessionRoots.Select(RealOrFull).ToHashSet(PathComparer);

        if (await _git.GetUnavailableReasonAsync(ct) is { } unavailable)
        {
            return (null, CheckpointOutcome.Unavailable, unavailable);
        }

        var roots = new List<(CheckpointRoot Root, ShadowRepository Repository)>();
        foreach (var root in checkpoint.Roots)
        {
            if (!allowed.Contains(RealOrFull(root.RootPath)))
            {
                return (null, CheckpointOutcome.NotFound, NotFoundMessage);
            }
            var repository = _repositories.TryOpen(root.RootPath, out _);
            if (repository is null || !await repository.CommitExistsAsync(root.CommitHash, ct))
            {
                return (null, CheckpointOutcome.NotFound, DataMissingMessage);
            }
            roots.Add((root, repository));
        }

        return (new RestoreTarget(session, checkpoint, roots), CheckpointOutcome.Ok, null);
    }

    private static async Task<List<RootRestorePlan>> PlanAsync(RestoreTarget target, string staging, CancellationToken ct)
    {
        var plans = new List<RootRestorePlan>();
        foreach (var (root, repository) in target.Roots)
        {
            var now = await repository.SnapshotAsync(ct);
            plans.Add(await RestorePlanner.BuildAsync(repository, root, now.CommitHash, root.CommitHash, staging, ct));
        }
        return plans;
    }

    private static async Task<(RootRestorePlan Plan, string Files, Dictionary<string, string> Links)> StageAsync(
        RootRestorePlan plan, string staging, CancellationToken ct)
    {
        var files = Path.Combine(staging, "files-" + Guid.NewGuid().ToString("N"));
        var regular = plan.Files
            .Where(f => f.Change != CheckpointFileChange.Delete && f.Mode != ShadowRawChange.SymlinkMode)
            .Select(f => f.Path)
            .ToList();
        await plan.Repository.StageAsync(plan.ToCommit, regular, staging, files, ct);
        return (plan, files, await RestoreApplier.ReadLinkTargetsAsync(plan, ct));
    }

    private async Task<Checkpoint> SaveUndoCheckpointAsync(RestoreTarget target, List<RootRestorePlan> plans, CancellationToken ct)
    {
        var undo = new Checkpoint
        {
            SessionId = target.Session.Id,
            MessageId = target.Checkpoint.MessageId,
            WorkspaceId = target.Checkpoint.WorkspaceId,
            Kind = Checkpoint.PreRestoreKind
        };
        foreach (var plan in plans)
        {
            await plan.Repository.SetRefAsync(undo.Id, plan.FromCommit, ct);
            undo.Roots.Add(new CheckpointRoot
            {
                RootId = plan.Root.RootId,
                RootName = plan.Root.RootName,
                RootPath = plan.Root.RootPath,
                CommitHash = plan.FromCommit,
                FileCount = plan.Root.FileCount
            });
        }
        undo.CommitHash = undo.Roots[0].CommitHash;
        undo.FileCount = undo.Roots.Sum(r => r.FileCount);
        undo.CreatedAtUtc = DateTime.UtcNow;
        _store.Insert(undo);
        return undo;
    }

    /// <summary>A restore failed midway: put every root back to the state snapshotted right before it.</summary>
    private async Task<CheckpointRestoreResult> RollBackAsync(
        RestoreTarget target, List<RootRestorePlan> plans, Checkpoint? undo, string staging, Exception failure)
    {
        try
        {
            foreach (var plan in plans)
            {
                var now = await plan.Repository.SnapshotAsync(CancellationToken.None);
                var back = await RestorePlanner.BuildAsync(plan.Repository, plan.Root, now.CommitHash, plan.FromCommit, staging, CancellationToken.None);
                var (_, files, links) = await StageAsync(back, staging, CancellationToken.None);
                RestoreApplier.Apply(back, files, links, beforeApplyFile: null);
            }
        }
        catch (Exception ex) when (ex is ShadowGitException or IOException or UnauthorizedAccessException or KeyNotFoundException)
        {
            await LogAsync("RestorePartial", false, $"session={target.Session.Id} checkpoint={target.Checkpoint.Id}: {failure.Message}; rollback: {ex.Message}");
            return new CheckpointRestoreResult(
                CheckpointOutcome.PartiallyRestored,
                $"Geri yükleme yarıda kaldı ({failure.Message}) ve otomatik geri alınamadı ({ex.Message}). Önceki durum kayıtlı; \"geri yüklemeyi geri al\" ile dönebilirsiniz.",
                UndoCheckpointId: undo?.Id);
        }

        await LogAsync("RestoreRolledBack", false, $"session={target.Session.Id} checkpoint={target.Checkpoint.Id}: {failure.Message}");
        return new CheckpointRestoreResult(
            CheckpointOutcome.RolledBack,
            $"Geri yükleme yapılamadı, dosyalar önceki durumuna döndürüldü: {failure.Message}",
            UndoCheckpointId: undo?.Id);
    }

    private async Task<ChatRewindPlan> RewindChatAsync(RestoreTarget target)
    {
        var rewind = ChatRewindPlanner.Plan(target.Session.Messages, target.Checkpoint.MessageId, target.Checkpoint.CreatedAtUtc);
        foreach (var message in rewind.Reactivated) message.IsCompacted = false;
        await _chatRepository.ApplyRewindAsync(
            target.Session.Id, rewind.Deleted.Select(m => m.Id).ToList(), rewind.Reactivated, CancellationToken.None);

        // Checkpoints of the deleted messages have nothing left to hang on; the undo checkpoint stays.
        var orphaned = _store.ListForSession(target.Session.Id)
            .Where(c => c.Kind == Checkpoint.TurnKind && c.CreatedAtUtc >= target.Checkpoint.CreatedAtUtc)
            .ToList();
        await RemoveAsync(orphaned, collectGarbage: false, CancellationToken.None);
        return rewind;
    }

    private static List<string> DiffRoots(RestoreTarget target) =>
        target.Roots.SelectMany(r => new[] { r.Root.RootPath, r.Repository.RootPath }).Distinct(StringComparer.Ordinal).ToList();

    private static string NewStagingDirectory(RestoreTarget target)
    {
        var directory = Path.Combine(target.Roots[0].Repository.StoreDirectory, "staging", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void DeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind inside the checkpoint store; harmless.
        }
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static string RealOrFull(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return path ?? string.Empty;
        return Path.TrimEndingDirectorySeparator(WorkspacePathGuard.ResolveRealPath(path) ?? Path.GetFullPath(path));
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
            // Logging must never fail a restore.
        }
    }

    private sealed record RestoreTarget(
        ChatSession Session,
        Checkpoint Checkpoint,
        List<(CheckpointRoot Root, ShadowRepository Repository)> Roots);
}
