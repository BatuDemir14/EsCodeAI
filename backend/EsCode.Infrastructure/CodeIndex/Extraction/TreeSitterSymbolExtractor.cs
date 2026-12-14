using System.Collections.Concurrent;
using TreeSitter;

namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>
/// Base of the tree-sitter extractors: parses the file and walks the tree once with a cursor (no recursion,
/// so deeply nested input cannot overflow the stack), visiting at most <see cref="MaxNodes"/> nodes.
/// </summary>
internal abstract class TreeSitterSymbolExtractor : ISymbolExtractor
{
    /// <summary>Upper bound of visited nodes per file; the rest of an oversized tree is ignored.</summary>
    public const int MaxNodes = 400_000;

    private static readonly ConcurrentDictionary<string, Language> Grammars = new(StringComparer.Ordinal);

    public abstract string Language { get; }

    public abstract IReadOnlyCollection<string> Extensions { get; }

    /// <summary>Name of the tree-sitter grammar for a file, e.g. <c>c-sharp</c>.</summary>
    protected abstract string GrammarFor(string relativePath);

    /// <summary>Looks at the current node. Returns false to skip its children.</summary>
    protected abstract bool Visit(SyntaxWalk walk);

    public FileExtraction Extract(string relativePath, string text)
    {
        var sink = new ExtractionSink();
        // Grammars are immutable and shared; a parser is cheap and not thread-safe, so each call gets its own.
        var grammar = Grammars.GetOrAdd(GrammarFor(relativePath), static name => new Language(name));
        using var parser = new Parser(grammar);
        using var tree = parser.Parse(text);
        if (tree is null) return FileExtraction.FileOnly(Language);

        using var cursor = tree.Walk();
        var walk = new SyntaxWalk(relativePath, text, sink);
        int depth = 0;
        int visited = 0;
        while (visited++ < MaxNodes)
        {
            var node = cursor.CurrentNode;
            bool descend = true;
            if (node.IsNamed)
            {
                walk.MoveTo(node, cursor.CurrentFieldName, depth);
                descend = Visit(walk);
            }

            if (descend && cursor.GotoFirstChild())
            {
                depth++;
                continue;
            }

            bool moved = false;
            while (!(moved = cursor.GotoNextSibling()))
            {
                if (!cursor.GotoParent()) break;
                depth--;
            }

            if (!moved) break;
        }

        return new FileExtraction(Language, sink.Symbols, sink.Edges);
    }
}
