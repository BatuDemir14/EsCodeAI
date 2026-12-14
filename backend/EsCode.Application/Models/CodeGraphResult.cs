namespace EsCode.Application.Models;

/// <summary>
/// A sub-graph of the workspace's code index, grouped into layers. Layers are inferred from project and
/// directory names (<see cref="LayersInferred"/> is always true) and edges are matched by name, not by a
/// compiler; both are best-effort. Layers, nodes and edges come in a fixed order, so the same index and
/// query give the same result.
/// </summary>
public sealed record CodeGraphResult(
    string Query,
    bool Indexed,
    IReadOnlyList<string> UnindexedRoots,
    IReadOnlyList<CodeGraphLayer> Layers,
    IReadOnlyList<CodeGraphEdge> Edges,
    CodeGraphTruncation Truncated,
    int Depth,
    int MaxNodes)
{
    public bool LayersInferred => true;

    public int NodeCount => Layers.Sum(l => l.Nodes.Count);

    public static CodeGraphResult Empty(string query, bool indexed, IReadOnlyList<string> unindexedRoots, int depth, int maxNodes) =>
        new(query, indexed, unindexedRoots, [], [], new CodeGraphTruncation(false, false, false), depth, maxNodes);
}
