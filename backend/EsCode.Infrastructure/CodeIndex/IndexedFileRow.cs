namespace EsCode.Infrastructure.CodeIndex;

/// <summary>What the index remembers about a file, for change detection.</summary>
internal sealed record IndexedFileRow(long Id, string Path, string Hash, long ModifiedTicks, long Size);
