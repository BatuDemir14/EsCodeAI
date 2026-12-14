namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>A declaration read for the graph, with the file it is in.</summary>
internal sealed record GraphSymbolRow(
    long FileId,
    string Path,
    string Language,
    string Name,
    string Kind,
    int StartLine,
    int EndLine,
    bool TopLevel);
