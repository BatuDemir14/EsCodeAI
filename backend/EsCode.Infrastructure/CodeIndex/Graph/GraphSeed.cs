namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>
/// A file a text query starts from: how many query tokens it matched, how well, and the declarations that
/// matched (empty when only the path did).
/// </summary>
internal sealed record GraphSeed(GraphFileRef File, int TokensMatched, int Score, IReadOnlyList<GraphSymbolRow> Symbols);
