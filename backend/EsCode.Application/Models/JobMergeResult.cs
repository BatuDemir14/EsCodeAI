namespace EsCode.Application.Models;

/// <summary>
/// Outcome of applying a job's branch to the user's current branch. On failure nothing in the user's repository
/// changed; <see cref="ConflictingFiles"/> lists the files that conflicted (the merge was aborted).
/// </summary>
public sealed record JobMergeResult(bool Success, string Message, IReadOnlyList<string> ConflictingFiles, string? MergeCommit = null)
{
    public static JobMergeResult Refused(string message) => new(false, message, []);
}
