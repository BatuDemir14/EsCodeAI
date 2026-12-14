using TreeSitter;

namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>
/// State of one pre-order walk over a syntax tree: the current node with its field name, the types and
/// field names of its ancestors, and the stack of enclosing symbols. Language extractors read it and report
/// symbols and edges through it.
/// </summary>
internal sealed class SyntaxWalk
{
    private readonly string _source;
    private readonly List<string> _typeAtDepth = [];
    private readonly List<string?> _fieldAtDepth = [];
    private readonly List<(int Depth, string QualifiedName, string Kind)> _containers = [];

    public SyntaxWalk(string relativePath, string source, ExtractionSink sink)
    {
        RelativePath = relativePath;
        _source = source;
        Sink = sink;
        Node = null!;
        Type = string.Empty;
    }

    public string RelativePath { get; }

    public ExtractionSink Sink { get; }

    public Node Node { get; private set; }

    public string Type { get; private set; }

    /// <summary>Field name of the current node in its parent, or null.</summary>
    public string? Field { get; private set; }

    public int Depth { get; private set; }

    public int Line => Node.StartPosition.Row + 1;

    /// <summary>Qualified name of the innermost enclosing symbol, or null at file level.</summary>
    public string? Container => _containers.Count == 0 ? null : _containers[^1].QualifiedName;

    public string? ContainerKind => _containers.Count == 0 ? null : _containers[^1].Kind;

    public string? AncestorType(int levelsUp) => Depth - levelsUp >= 0 ? _typeAtDepth[Depth - levelsUp] : null;

    public string? AncestorField(int levelsUp) => Depth - levelsUp >= 0 ? _fieldAtDepth[Depth - levelsUp] : null;

    public string? ParentType => AncestorType(1);

    internal void MoveTo(Node node, string? field, int depth)
    {
        Node = node;
        Type = node.Type;
        Field = field;
        Depth = depth;

        while (_typeAtDepth.Count <= depth)
        {
            _typeAtDepth.Add(string.Empty);
            _fieldAtDepth.Add(null);
        }

        _typeAtDepth[depth] = Type;
        _fieldAtDepth[depth] = field;
        while (_containers.Count > 0 && _containers[^1].Depth >= depth)
        {
            _containers.RemoveAt(_containers.Count - 1);
        }
    }

    /// <summary>Text of a node, cut to <paramref name="maxLength"/> characters.</summary>
    public string Text(Node node, int maxLength = ExtractionSink.MaxNameLength)
    {
        int start = Math.Clamp(node.StartIndex, 0, _source.Length);
        int end = Math.Clamp(node.EndIndex, start, _source.Length);
        return _source.Substring(start, Math.Min(end - start, maxLength));
    }

    /// <summary>
    /// The last identifier of a type or callee expression: <c>A.B.C&lt;T&gt;</c> gives <c>C</c>.
    /// Empty when the text does not end in a plain name.
    /// </summary>
    public string SimpleName(Node node)
    {
        var text = Text(node);
        int generic = text.IndexOf('<');
        if (generic >= 0) text = text[..generic];
        int call = text.IndexOf('(');
        if (call >= 0) text = text[..call];
        int dot = text.LastIndexOf('.');
        if (dot >= 0) text = text[(dot + 1)..];
        text = text.Trim().TrimEnd('?');
        return text.Length > 0 && text.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '$') ? text : string.Empty;
    }

    /// <summary>Declares the current node as a symbol and makes it the container of its children.</summary>
    public void DeclareSymbol(string kind, Node? nameNode = null, Node? bodyNode = null)
    {
        nameNode ??= Node.GetChildForField("name");
        if (nameNode is null) return;

        var name = ExtractionSink.CleanName(Text(nameNode));
        if (name.Length == 0) return;

        bodyNode ??= Node.GetChildForField("body");
        int start = Math.Clamp(Node.StartIndex, 0, _source.Length);
        int end = Math.Clamp(bodyNode?.StartIndex ?? Node.EndIndex, start, _source.Length);
        var head = _source.Substring(start, Math.Min(end - start, 600));
        if (bodyNode is null)
        {
            int newline = head.IndexOfAny(['\r', '\n']);
            if (newline > 0) head = head[..newline];
        }

        var signature = ExtractionSink.OneLine(head, ExtractionSink.MaxSignatureLength).TrimEnd('{', ' ');
        if (signature.EndsWith("=>", StringComparison.Ordinal)) signature = signature[..^2];
        signature = signature.TrimEnd(':', '=', ' ');
        var container = Container;
        if (Sink.AddSymbol(name, kind, container, Line, Node.EndPosition.Row + 1, signature))
        {
            var qualified = container is null || container.Length > 300 ? name : container + "." + name;
            _containers.Add((Depth, qualified, kind));
        }
    }

    public void AddEdge(string kind, string target, string? targetPath = null) =>
        Sink.AddEdge(kind, Container, target, Line, targetPath);
}
