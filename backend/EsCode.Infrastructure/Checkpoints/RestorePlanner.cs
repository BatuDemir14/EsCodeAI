using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Checkpoints;

/// <summary>
/// Turns the diff between "now" and a checkpoint into the exact list of files a restore deletes, rewrites or
/// recreates. The preview shows this plan and the restore applies this plan, so they cannot disagree.
/// </summary>
public static class RestorePlanner
{
    private const int MaxDirectoryEntries = 20_000;

    public static async Task<RootRestorePlan> BuildAsync(
        ShadowRepository repository,
        CheckpointRoot root,
        string fromCommit,
        string toCommit,
        string stagingDirectory,
        CancellationToken ct)
    {
        var plan = new RootRestorePlan { Root = root, Repository = repository, FromCommit = fromCommit, ToCommit = toCommit };
        var deletes = new List<string>();
        var writes = new List<PlannedFile>();

        foreach (var change in await repository.DiffAsync(fromCommit, toCommit, ct))
        {
            if (!CheckpointPathRules.IsSafeRelativePath(change.Path) || CheckpointPathRules.IsProtected(change.Path))
            {
                plan.Skipped.Add(new CheckpointSkippedFile(change.Path, CheckpointSkippedFile.Protected));
            }
            else if (change.OldMode == ShadowRawChange.GitLinkMode || change.NewMode == ShadowRawChange.GitLinkMode)
            {
                plan.Skipped.Add(new CheckpointSkippedFile(change.Path, CheckpointSkippedFile.NestedRepository));
            }
            else if (change.Status == 'D')
            {
                deletes.Add(change.Path);
            }
            else if (change.Status == 'A')
            {
                writes.Add(new PlannedFile(change.Path, CheckpointFileChange.Recreate, change.NewMode, change.NewSha));
            }
            else if (change.Status is 'M' or 'T')
            {
                writes.Add(new PlannedFile(change.Path, CheckpointFileChange.Modify, change.NewMode, change.NewSha));
            }
            else
            {
                plan.Skipped.Add(new CheckpointSkippedFile(change.Path, CheckpointSkippedFile.Blocked));
            }
        }

        // A file that only looks new because the ignore rules changed since the checkpoint must not be deleted.
        var ignoredThen = await repository.IgnoredByRulesOfAsync(toCommit, deletes, stagingDirectory, ct);
        var deleteSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in deletes)
        {
            if (ignoredThen.Contains(path))
            {
                plan.Skipped.Add(new CheckpointSkippedFile(path, CheckpointSkippedFile.IgnoredAtCheckpoint));
            }
            else
            {
                deleteSet.Add(path);
                plan.Files.Add(new PlannedFile(path, CheckpointFileChange.Delete, string.Empty, string.Empty));
            }
        }

        foreach (var write in writes)
        {
            var reason = WhyNotWritable(repository.RootPath, write, deleteSet);
            if (reason is null)
            {
                plan.Files.Add(write);
            }
            else
            {
                plan.Skipped.Add(new CheckpointSkippedFile(write.Path, reason));
            }
        }

        return plan;
    }

    /// <summary>Null when the file can be written once the planned deletions are done; otherwise the skip reason.</summary>
    private static string? WhyNotWritable(string root, PlannedFile write, HashSet<string> deleteSet)
    {
        var parts = write.Path.Split('/');
        var current = root;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            current = Path.Combine(current, parts[i]);
            var prefix = string.Join('/', parts.Take(i + 1));
            if (IsLink(current) || File.Exists(current))
            {
                // A file or link sits where a folder is needed; fine only if the restore removes it first.
                // Once it is gone the path below it is free, whatever a link shows there now.
                return deleteSet.Contains(prefix) ? null : CheckpointSkippedFile.Blocked;
            }
            if (!Directory.Exists(current)) break;
        }

        var full = Path.Combine(root, write.Path.Replace('/', Path.DirectorySeparatorChar));
        if (IsLink(full) || File.Exists(full))
        {
            // Not in the "now" snapshot yet present on disk: an ignored or excluded file. Never overwritten.
            return write.Change == CheckpointFileChange.Recreate ? CheckpointSkippedFile.ExistsUntracked : null;
        }
        if (Directory.Exists(full))
        {
            int budget = MaxDirectoryEntries;
            return OnlyHoldsDeletedFiles(full, write.Path, deleteSet, ref budget) ? null : CheckpointSkippedFile.Blocked;
        }
        return null;
    }

    private static bool OnlyHoldsDeletedFiles(string directory, string relative, HashSet<string> deleteSet, ref int budget)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            if (--budget < 0) return false;
            var child = relative + "/" + Path.GetFileName(entry);
            if (!IsLink(entry) && Directory.Exists(entry))
            {
                if (!OnlyHoldsDeletedFiles(entry, child, deleteSet, ref budget)) return false;
            }
            else if (!deleteSet.Contains(child))
            {
                return false;
            }
        }
        return true;
    }

    public static bool IsLink(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.LinkTarget is not null || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                || (Directory.Exists(path) && new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
