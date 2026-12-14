namespace EsCode.Infrastructure.CodeIndex;

/// <summary>Queued background work: a build of a root, or the refresh of one file when <paramref name="RelativePath"/> is set.</summary>
internal sealed record CodeIndexJob(string RootPath, bool Force, string? RelativePath = null);
