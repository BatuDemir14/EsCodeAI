using System.Text;

namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>
/// Collects what an extractor finds in one file and enforces the per-file limits, so a huge or hostile file
/// cannot flood the index. Names and signatures are capped and reduced to a single line.
/// </summary>
internal sealed class ExtractionSink
{
    public const int MaxSymbols = 5_000;
    public const int MaxEdges = 20_000;
    public const int MaxNameLength = 200;
    public const int MaxSignatureLength = 200;

    private readonly List<ExtractedSymbol> _symbols = [];
    private readonly List<ExtractedEdge> _edges = [];
    private readonly HashSet<(string, string?, string, int)> _seenEdges = [];

    public IReadOnlyList<ExtractedSymbol> Symbols => _symbols;

    public IReadOnlyList<ExtractedEdge> Edges => _edges;

    public bool AddSymbol(string name, string kind, string? container, int startLine, int endLine, string signature)
    {
        name = CleanName(name);
        if (name.Length == 0 || _symbols.Count >= MaxSymbols) return false;

        _symbols.Add(new ExtractedSymbol(
            name,
            kind,
            container,
            startLine,
            Math.Max(startLine, endLine),
            OneLine(signature, MaxSignatureLength)));
        AddEdge(CodeEdgeKinds.Defines, container, name, startLine);
        return true;
    }

    public void AddEdge(string kind, string? source, string target, int line, string? targetPath = null)
    {
        target = CleanName(target);
        if (target.Length == 0 || _edges.Count >= MaxEdges) return;
        if (!_seenEdges.Add((kind, source, target, line))) return;
        _edges.Add(new ExtractedEdge(kind, source, target, line, targetPath));
    }

    public static string CleanName(string? name) => OneLine(name, MaxNameLength);

    /// <summary>Collapses whitespace and control characters to single spaces and cuts to <paramref name="maxLength"/>.</summary>
    public static string OneLine(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var sb = new StringBuilder(Math.Min(text.Length, maxLength));
        bool pendingSpace = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(c);
            if (sb.Length >= maxLength) break;
        }

        return sb.ToString();
    }
}
