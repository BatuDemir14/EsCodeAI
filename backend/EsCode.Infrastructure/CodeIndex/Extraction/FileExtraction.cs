namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>Everything the index stores about the content of one file.</summary>
internal sealed record FileExtraction(
    string Language,
    IReadOnlyList<ExtractedSymbol> Symbols,
    IReadOnlyList<ExtractedEdge> Edges)
{
    public static FileExtraction FileOnly(string language) => new(language, [], []);
}
