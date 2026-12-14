namespace EsCode.Infrastructure.CodeIndex;

/// <summary>
/// Queued background work: a build of a root, or the refresh of one file when <paramref name="RelativePath"/>
/// is set. <paramref name="Generation"/> is the root's generation when the job was queued; deleting the index
/// starts a new generation, so work queued before the delete is dropped instead of recreating the index.
/// </summary>
internal sealed record CodeIndexJob(string RootPath, bool Force, int Generation, string? RelativePath = null);
