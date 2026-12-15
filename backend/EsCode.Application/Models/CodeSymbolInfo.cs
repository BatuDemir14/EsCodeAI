namespace EsCode.Application.Models;

/// <summary>A symbol of the code index: where it is declared and its one-line signature.</summary>
public sealed record CodeSymbolInfo(
    string Path,
    string Name,
    string Kind,
    int StartLine,
    int EndLine,
    string Signature,
    string? Container);
