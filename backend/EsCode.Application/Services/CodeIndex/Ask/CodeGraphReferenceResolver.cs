using EsCode.Application.Models;

namespace EsCode.Application.Services.CodeIndex.Ask;

/// <summary>
/// Maps what a model wrote for a file — a handle (<c>N2</c>, <c>[N2]</c>), a node id (<c>api:src/x.ts</c>), a path,
/// a file name or a declaration name — to a node of the graph. Unknown references resolve to null.
/// </summary>
public sealed class CodeGraphReferenceResolver
{
    private readonly IReadOnlyDictionary<string, string> _handles;
    private readonly Dictionary<string, CodeGraphNode> _byId;
    private readonly List<CodeGraphNode> _nodes;

    public CodeGraphReferenceResolver(CodeGraphResult graph, IReadOnlyDictionary<string, string> handles)
    {
        _handles = handles;
        _nodes = graph.Layers.SelectMany(l => l.Nodes).ToList();
        _byId = new Dictionary<string, CodeGraphNode>(StringComparer.Ordinal);
        foreach (var node in _nodes) _byId.TryAdd(node.Id, node);
    }

    public IReadOnlyCollection<CodeGraphNode> Nodes => _nodes;

    public CodeGraphNode? Find(string id) => _byId.GetValueOrDefault(id);

    public CodeGraphNode? Resolve(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        var text = reference.Trim().Trim('[', ']', '(', ')', '`', '"', '\'', '*', ' ', '.', ',');
        if (text.Length == 0) return null;

        if (_handles.TryGetValue(text, out var handled)) return Find(handled);
        if (_byId.TryGetValue(text, out var exact)) return exact;

        var path = StripLine(text).Replace('\\', '/');
        var byPath = _nodes.FirstOrDefault(n => string.Equals(n.Path, path, StringComparison.OrdinalIgnoreCase) ||
                                                string.Equals(n.Id, path, StringComparison.OrdinalIgnoreCase));
        if (byPath is not null) return byPath;

        if (path.Contains('/'))
        {
            var suffix = _nodes.Where(n => n.Path.EndsWith("/" + path.TrimStart('/'), StringComparison.OrdinalIgnoreCase) ||
                                           path.EndsWith("/" + n.Path, StringComparison.OrdinalIgnoreCase)).ToList();
            if (suffix.Count == 1) return suffix[0];
        }

        var byName = _nodes.Where(n => string.Equals(FileName(n.Path), path, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byName.Count == 1) return byName[0];

        var bySymbol = _nodes.Where(n => n.Symbol is not null && string.Equals(n.Symbol, text, StringComparison.OrdinalIgnoreCase)).ToList();
        return bySymbol.Count == 1 ? bySymbol[0] : null;
    }

    /// <summary>The handle text without a trailing <c>:12</c> line number.</summary>
    public static string StripLine(string text)
    {
        int colon = text.LastIndexOf(':');
        return colon > 0 && colon < text.Length - 1 && text[(colon + 1)..].All(char.IsAsciiDigit) ? text[..colon] : text;
    }

    public static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];
}
