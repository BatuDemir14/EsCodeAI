namespace EsCode.Application.Models;

/// <summary>A file of the prompt map: how many other files depend on it and its top-level symbols.</summary>
public sealed record CodeMapFile(string Path, int Degree, IReadOnlyList<string> Symbols);
