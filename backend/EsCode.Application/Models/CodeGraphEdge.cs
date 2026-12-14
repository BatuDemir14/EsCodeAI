namespace EsCode.Application.Models;

/// <summary>
/// A relation between two files of the sub-graph: <paramref name="From"/> uses <paramref name="To"/>.
/// <paramref name="Kind"/> is an edge kind of the index (<c>imports</c>, <c>calls</c>, <c>references</c>,
/// <c>inherits</c>, <c>implements</c>), <paramref name="Target"/> the name or import specifier that links
/// them and <paramref name="Line"/> its first occurrence in <paramref name="From"/>.
/// <paramref name="CrossRoot"/> marks an edge between two workspace roots.
/// </summary>
public sealed record CodeGraphEdge(
    string From,
    string To,
    string Kind,
    bool CrossRoot,
    string Target,
    int Line);
