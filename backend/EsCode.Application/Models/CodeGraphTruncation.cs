namespace EsCode.Application.Models;

/// <summary>
/// What a sub-graph leaves out: <paramref name="Nodes"/> the node limit was reached, <paramref name="Depth"/>
/// the files at the last level were not expanded, <paramref name="Seeds"/> more files matched the query than
/// were used as starting points.
/// </summary>
public sealed record CodeGraphTruncation(bool Nodes, bool Depth, bool Seeds)
{
    public bool Any => Nodes || Depth || Seeds;
}
