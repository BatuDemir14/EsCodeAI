namespace EsCode.Application.Models;

/// <summary>
/// A file of the sub-graph. <paramref name="Id"/> is <c>rootName:path</c>. <paramref name="Symbol"/> is the
/// declaration the file stands for (the one that matched the query, else its main top-level declaration) with
/// its <paramref name="Kind"/> and <paramref name="Line"/>; a file without declarations has kind <c>file</c>.
/// <paramref name="Depth"/> is the distance from the starting points (0 for a starting point).
/// <paramref name="LayerRule"/> names the rule that put the file in its layer.
/// </summary>
public sealed record CodeGraphNode(
    string Id,
    string Root,
    string Path,
    string? Symbol,
    string Kind,
    int Line,
    int Depth,
    bool Seed,
    string LayerRule);
