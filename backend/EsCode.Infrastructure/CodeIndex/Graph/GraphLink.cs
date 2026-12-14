namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>
/// A relation found while expanding <paramref name="Anchor"/>: it uses <paramref name="Other"/>, or is used
/// by it when <paramref name="Incoming"/>. <paramref name="Declaration"/> is the declaration of
/// <paramref name="Other"/> the link points at, when known.
/// </summary>
internal sealed record GraphLink(
    GraphNode Anchor,
    bool Incoming,
    GraphFileRef Other,
    string Kind,
    string Target,
    int Line,
    GraphSymbolRow? Declaration = null);
