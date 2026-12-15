namespace EsCode.Application.Models;

/// <summary>One file changed by a background job, relative to the repository top (Git's <c>/</c> separators).</summary>
/// <param name="Status"><c>A</c> added, <c>M</c> modified, <c>D</c> deleted, <c>T</c> type change.</param>
public sealed record JobFileChange(string Path, string Status, int AddedLines, int RemovedLines, bool IsBinary);
