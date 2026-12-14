namespace EsCode.Infrastructure.Checkpoints;

/// <summary>A snapshot commit in a shadow repository and how many files it holds.</summary>
public sealed record ShadowSnapshot(string CommitHash, int FileCount);
