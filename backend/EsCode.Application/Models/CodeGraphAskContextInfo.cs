namespace EsCode.Application.Models;

/// <summary>How much of the graph a question was answered from (shown under the answer).</summary>
public sealed record CodeGraphAskContextInfo(int Nodes, int Edges, int Snippets, int SkippedSecretFiles, bool Truncated);
