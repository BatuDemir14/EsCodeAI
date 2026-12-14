namespace EsCode.Application.Models;

/// <summary>One inferred architectural layer with the nodes classified into it.</summary>
public sealed record CodeGraphLayer(string Id, string Label, IReadOnlyList<CodeGraphNode> Nodes);
