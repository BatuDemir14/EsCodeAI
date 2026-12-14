namespace EsCode.Application.Models;

/// <summary>
/// Outcome of syncing one file to its language server. <paramref name="NextPublish"/> completes with the
/// diagnostics the server publishes for the file after this sync (it never faults; it may never complete when
/// the server does not answer, so callers wait on it with a time limit).
/// </summary>
public sealed record DocumentSyncResult(
    bool Accepted,
    string? Language,
    string? Reason,
    Task<IReadOnlyList<DiagnosticEntry>>? NextPublish)
{
    public static DocumentSyncResult Skipped(string? language, string reason) => new(false, language, reason, null);
}
