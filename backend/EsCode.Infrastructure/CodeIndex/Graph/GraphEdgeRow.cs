namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>An edge read for the graph, with the file it starts in.</summary>
internal sealed record GraphEdgeRow(
    long FileId,
    string Path,
    string Language,
    string Kind,
    string Target,
    string? TargetPath,
    int Line);
