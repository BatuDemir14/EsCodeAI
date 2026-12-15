namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>A file of one root's index.</summary>
internal sealed record GraphFileRow(long FileId, string Path, string Language);
