namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>
/// Decides which files a used name means. The index stores names, not resolved symbols, so this is a
/// heuristic, the same one in both directions of an edge:
/// <list type="bullet">
/// <item>only top-level declarations of the same language family count (TypeScript and JavaScript are one family);</item>
/// <item>a name the using file declares itself points nowhere else;</item>
/// <item>declarations in the using file's own root win; only when there is none are other roots considered (a cross-root edge);</item>
/// <item>a name with more than <see cref="MaxDeclarations"/> candidate files is too ambiguous and is dropped.</item>
/// </list>
/// </summary>
internal sealed class GraphNameResolver
{
    public const int MaxDeclarations = 3;

    private readonly IReadOnlyList<GraphRoot> _roots;
    private readonly Dictionary<string, List<(GraphFileRef File, GraphSymbolRow Symbol)>> _declarations = new(StringComparer.Ordinal);

    public GraphNameResolver(IReadOnlyList<GraphRoot> roots)
    {
        _roots = roots;
    }

    /// <summary>Loads the declarations of the names not seen before, from every root.</summary>
    public void Load(IEnumerable<string> names)
    {
        var missing = names.Where(n => !_declarations.ContainsKey(n)).Distinct(StringComparer.Ordinal).ToList();
        if (missing.Count == 0) return;

        foreach (var name in missing) _declarations[name] = [];
        foreach (var root in _roots)
        {
            foreach (var symbol in root.Reader.Definers(missing))
            {
                var list = _declarations[symbol.Name];
                // One entry per file: the first declaration of the name in it.
                if (list.Exists(d => d.File.Root == root && d.File.FileId == symbol.FileId)) continue;
                list.Add((new GraphFileRef(root, symbol.FileId, symbol.Path, symbol.Language), symbol));
            }
        }
    }

    /// <summary>The files <paramref name="name"/> means when used in the given file. <see cref="Load"/> the name first.</summary>
    public IReadOnlyList<(GraphFileRef File, GraphSymbolRow Symbol)> Resolve(GraphRoot root, long fileId, string language, string name)
    {
        if (!_declarations.TryGetValue(name, out var all) || all.Count == 0) return [];

        var family = Family(language);
        var sameLanguage = all.Where(d => Family(d.File.Language) == family).ToList();
        if (sameLanguage.Exists(d => d.File.Root == root && d.File.FileId == fileId)) return [];

        var own = sameLanguage.Where(d => d.File.Root == root).ToList();
        var candidates = own.Count > 0 ? own : sameLanguage;
        return candidates.Count is 0 or > MaxDeclarations ? [] : candidates;
    }

    private static string Family(string language) => language is "typescript" or "javascript" ? "script" : language;
}
