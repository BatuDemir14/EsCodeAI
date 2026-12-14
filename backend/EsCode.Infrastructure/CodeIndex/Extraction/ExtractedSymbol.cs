namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>A declaration found in one file. Lines are 1-based; <paramref name="Container"/> is the enclosing symbol.</summary>
internal sealed record ExtractedSymbol(
    string Name,
    string Kind,
    string? Container,
    int StartLine,
    int EndLine,
    string Signature);
