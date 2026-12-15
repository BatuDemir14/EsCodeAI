namespace EsCode.Application.Models;

/// <summary>A file that differs from the checkpoint but that a restore deliberately leaves alone.</summary>
public sealed record CheckpointSkippedFile(string Path, string Reason)
{
    /// <summary>Would be recreated, but an ignored or excluded file already occupies the path.</summary>
    public const string ExistsUntracked = "exists-untracked";
    /// <summary>Would be deleted, but the ignore rules of the checkpoint cover it, so it may predate the checkpoint.</summary>
    public const string IgnoredAtCheckpoint = "ignored-at-checkpoint";
    /// <summary>A nested Git repository; those are never snapshotted or restored.</summary>
    public const string NestedRepository = "nested-repository";
    /// <summary>A secret/credential file or an unsafe path; never written or deleted by a restore.</summary>
    public const string Protected = "protected";
    /// <summary>Another file or folder that the restore keeps is in the way.</summary>
    public const string Blocked = "blocked";
}
