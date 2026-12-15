namespace EsCode.Application.Models;

/// <summary>
/// State of the code index of one workspace root. <see cref="State"/> is <c>none</c> (no index),
/// <c>queued</c>, <c>indexing</c>, <c>ready</c> or <c>failed</c>; the progress numbers are only meaningful
/// while indexing.
/// </summary>
public sealed record CodeIndexStatus(
    string RootPath,
    bool Exists,
    string State,
    int FileCount,
    int SymbolCount,
    int EdgeCount,
    DateTime? LastUpdatedUtc,
    int ProgressProcessed,
    int ProgressTotal,
    string? Error,
    CodeIndexRunResult? LastRun,
    string? Warning)
{
    public const string StateNone = "none";
    public const string StateQueued = "queued";
    public const string StateIndexing = "indexing";
    public const string StateReady = "ready";
    public const string StateFailed = "failed";
}
