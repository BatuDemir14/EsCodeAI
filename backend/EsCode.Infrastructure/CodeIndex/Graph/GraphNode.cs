namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>A file while the graph is being built.</summary>
internal sealed class GraphNode
{
    public GraphNode(int order, GraphFileRef file, int depth, bool seed)
    {
        Order = order;
        File = file;
        Depth = depth;
        Seed = seed;
    }

    /// <summary>Insertion order; the graph is walked and reported in it.</summary>
    public int Order { get; }

    public GraphFileRef File { get; }

    public int Depth { get; }

    public bool Seed { get; }

    /// <summary>The declaration the node is shown as; filled from the match, the link that found it or the file's main declaration.</summary>
    public string? Symbol { get; set; }

    public string Kind { get; set; } = "file";

    public int Line { get; set; } = 1;

    /// <summary>
    /// For a starting point matched by declarations rather than by its path: only these declarations (their
    /// names and line ranges) take part, so a large file does not drag in everything else it contains. The
    /// file's imports always take part: they belong to the file, not to one declaration.
    /// </summary>
    public List<GraphSymbolRow>? Focus { get; set; }

    public List<GraphSymbolRow>? TopLevel { get; set; }

    /// <summary>Names other files can use this node by.</summary>
    public IEnumerable<string> Names => (Focus ?? TopLevel ?? []).Select(s => s.Name);

    /// <summary>False for an edge of a focused starting point that lies outside the matched declarations.</summary>
    public bool Covers(int line) => Focus is null || Focus.Any(s => line >= s.StartLine && line <= s.EndLine);
}
