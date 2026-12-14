using EsCode.Application.Models;
using EsCode.Application.Services.CodeIndex;
using EsCode.Infrastructure.CodeIndex.Extraction;

namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>
/// Builds a layered sub-graph over the indexes of all roots of a workspace: starting files, then a
/// breadth-first walk along the edges, level by level, until the depth or the node limit is reached. Nodes
/// are files; the edges kept are all resolvable edges between the files of the result.
/// </summary>
internal sealed class WorkspaceGraphBuilder
{
    /// <summary>Uses of the names of one level read per root; a hub beyond this is cut by the node limit anyway.</summary>
    private const int MaxIncomingRows = 20_000;

    private readonly IReadOnlyList<GraphRoot> _roots;
    private readonly CodeGraphQuery _query;
    private readonly CodeLayerClassifier _classifier;
    private readonly GraphNameResolver _names;
    private readonly GraphImportResolver _imports;
    private readonly Dictionary<(int Root, long FileId), GraphNode> _nodes = [];
    private readonly List<GraphNode> _ordered = [];
    private readonly Dictionary<(int From, int To, string Kind), (string Target, int Line)> _edges = [];
    private bool _nodeLimitHit;

    public WorkspaceGraphBuilder(IReadOnlyList<GraphRoot> roots, CodeGraphQuery query, CodeLayerClassifier classifier)
    {
        _roots = roots;
        _query = query;
        _classifier = classifier;
        _names = new GraphNameResolver(roots);
        _imports = new GraphImportResolver(roots);
    }

    public CodeGraphResult Build(string label, IReadOnlyList<string> unindexedRoots)
    {
        int depth = _query.EffectiveDepth;
        int maxNodes = _query.EffectiveMaxNodes;
        var frontier = Seeds(out bool moreSeeds);
        if (frontier.Count == 0) return CodeGraphResult.Empty(label, true, unindexedRoots, depth, maxNodes);

        for (int level = 1; level <= depth && frontier.Count > 0; level++)
        {
            LoadTopLevel(frontier);
            var next = new List<GraphNode>();
            foreach (var link in Interleave(Expand(frontier)))
            {
                if (!_nodes.TryGetValue(link.Other.Key, out var other))
                {
                    if (_ordered.Count >= maxNodes)
                    {
                        _nodeLimitHit = true;
                        continue;
                    }

                    other = AddNode(link.Other, level, seed: false);
                    if (link.Declaration is { } declaration) Show(other, declaration);
                    next.Add(other);
                }

                AddEdge(link.Incoming ? other : link.Anchor, link.Incoming ? link.Anchor : other, link.Kind, link.Target, link.Line);
            }

            frontier = next;
        }

        // The files of the last level were not expanded: add the edges among the files already in the graph.
        LoadTopLevel(_ordered);
        foreach (var link in Expand(_ordered, onlyKnownNodes: true))
        {
            if (_nodes.TryGetValue(link.Other.Key, out var other)) AddEdge(link.Anchor, other, link.Kind, link.Target, link.Line);
        }

        return Result(label, unindexedRoots, new CodeGraphTruncation(_nodeLimitHit, frontier.Count > 0, moreSeeds), depth, maxNodes);
    }

    private List<GraphNode> Seeds(out bool more)
    {
        more = false;
        if (!string.IsNullOrWhiteSpace(_query.NodeId))
        {
            return SeedFromNodeId(_query.NodeId) is { } file ? [AddNode(file, 0, seed: true)] : [];
        }

        var seeds = new List<GraphNode>();
        foreach (var seed in GraphSeedFinder.Find(_roots, _query.Text, Math.Min(CodeGraphQuery.MaxSeeds, _query.EffectiveMaxNodes), out more))
        {
            var node = AddNode(seed.File, 0, seed: true);
            seeds.Add(node);
            if (seed.Symbols.Count == 0) continue;

            // A match on a member counts for the top-level declaration that contains it.
            var topLevel = seed.File.Root.Reader.TopLevelSymbols([seed.File.FileId]);
            node.TopLevel = topLevel;
            var focus = seed.Symbols
                .Select(s => s.TopLevel ? s : topLevel.FirstOrDefault(t => s.StartLine >= t.StartLine && s.EndLine <= t.EndLine))
                .OfType<GraphSymbolRow>()
                .DistinctBy(s => (s.Name, s.StartLine))
                .ToList();
            if (focus.Count == 0) continue;
            node.Focus = focus;
            Show(node, focus[0]);
        }

        return seeds;
    }

    /// <summary><c>rootName:path</c>; without a root name the path is looked up in every root.</summary>
    private GraphFileRef? SeedFromNodeId(string nodeId)
    {
        foreach (var root in _roots)
        {
            var prefix = root.Name + ":";
            if (!nodeId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var file = root.Reader.FilesByPath([nodeId[prefix.Length..].Replace('\\', '/').Trim('/')]).FirstOrDefault();
            if (file is not null) return new GraphFileRef(root, file.FileId, file.Path, file.Language);
        }

        var path = nodeId.Replace('\\', '/').Trim('/');
        foreach (var root in _roots)
        {
            var file = root.Reader.FilesByPath([path]).FirstOrDefault();
            if (file is not null) return new GraphFileRef(root, file.FileId, file.Path, file.Language);
        }

        return null;
    }

    private GraphNode AddNode(GraphFileRef file, int depth, bool seed)
    {
        var node = new GraphNode(_ordered.Count, file, depth, seed);
        _nodes[file.Key] = node;
        _ordered.Add(node);
        return node;
    }

    private static void Show(GraphNode node, GraphSymbolRow symbol)
    {
        node.Symbol = symbol.Name;
        node.Kind = symbol.Kind;
        node.Line = symbol.StartLine;
    }

    private void AddEdge(GraphNode from, GraphNode to, string kind, string target, int line)
    {
        if (from == to) return;
        var key = (from.Order, to.Order, kind);
        if (!_edges.TryGetValue(key, out var known) || line < known.Line) _edges[key] = (target, line);
    }

    private void LoadTopLevel(IReadOnlyList<GraphNode> nodes)
    {
        foreach (var group in nodes.Where(n => n.TopLevel is null).GroupBy(n => n.File.Root))
        {
            var byFile = group.Key.Reader.TopLevelSymbols(group.Select(n => n.File.FileId).ToList()).ToLookup(s => s.FileId);
            foreach (var node in group) node.TopLevel = byFile[node.File.FileId].ToList();
        }
    }

    /// <summary>
    /// The links of a set of nodes. With <paramref name="onlyKnownNodes"/> only outgoing links to names the
    /// graph's own files declare are looked at (enough to find the edges among them).
    /// </summary>
    private List<GraphLink> Expand(IReadOnlyList<GraphNode> nodes, bool onlyKnownNodes = false)
    {
        var links = new List<GraphLink>();
        if (onlyKnownNodes || _query.FollowsDependencies) links.AddRange(Outgoing(nodes, onlyKnownNodes));
        if (!onlyKnownNodes && _query.FollowsDependents) links.AddRange(Incoming(nodes));
        return links;
    }

    private List<GraphLink> Outgoing(IReadOnlyList<GraphNode> nodes, bool onlyKnownNodes)
    {
        var known = onlyKnownNodes ? _ordered.SelectMany(n => n.Names).ToHashSet(StringComparer.Ordinal) : null;
        var edges = new List<(GraphNode Node, GraphEdgeRow Edge)>();
        foreach (var group in nodes.GroupBy(n => n.File.Root))
        {
            var byFile = group.ToDictionary(n => n.File.FileId);
            var rows = group.Key.Reader.OutgoingEdges(byFile.Keys.ToList())
                .Where(e => e.Kind == CodeEdgeKinds.Imports || (byFile[e.FileId].Covers(e.Line) && (known is null || known.Contains(e.Target))))
                .ToList();
            _imports.Preload(group.Key, rows.Where(e => e.Kind == CodeEdgeKinds.Imports && e.TargetPath is not null).Select(e => e.TargetPath!));
            edges.AddRange(rows.Select(e => (byFile[e.FileId], e)));
        }

        _names.Load(edges.Where(e => e.Edge.Kind != CodeEdgeKinds.Imports).Select(e => e.Edge.Target));

        var links = new List<GraphLink>();
        foreach (var (node, edge) in edges)
        {
            if (edge.Kind == CodeEdgeKinds.Imports)
            {
                if (_imports.Resolve(node.File.Root, edge) is { } file) links.Add(new GraphLink(node, false, file, edge.Kind, edge.Target, edge.Line));
                continue;
            }

            foreach (var (file, symbol) in _names.Resolve(node.File.Root, edge.FileId, edge.Language, edge.Target))
            {
                links.Add(new GraphLink(node, false, file, edge.Kind, edge.Target, edge.Line, symbol));
            }
        }

        return links;
    }

    private List<GraphLink> Incoming(IReadOnlyList<GraphNode> nodes)
    {
        var links = new List<GraphLink>();
        var byName = new Dictionary<string, List<GraphNode>>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            foreach (var name in node.Names.Distinct(StringComparer.Ordinal))
            {
                if (!byName.TryGetValue(name, out var list)) byName[name] = list = [];
                list.Add(node);
            }
        }

        _names.Load(byName.Keys);
        foreach (var root in _roots)
        {
            foreach (var edge in root.Reader.EdgesTargeting(byName.Keys, MaxIncomingRows))
            {
                var declaring = _names.Resolve(root, edge.FileId, edge.Language, edge.Target);
                if (declaring.Count == 0) continue;
                var source = new GraphFileRef(root, edge.FileId, edge.Path, edge.Language);
                foreach (var node in byName[edge.Target])
                {
                    if (declaring.Any(d => d.File.Key == node.File.Key)) links.Add(new GraphLink(node, true, source, edge.Kind, edge.Target, edge.Line));
                }
            }
        }

        foreach (var (file, source, edge) in _imports.ImportersOf(nodes.Select(n => n.File).ToList()))
        {
            links.Add(new GraphLink(_nodes[file.Key], true, source, edge.Kind, edge.Target, edge.Line));
        }

        return links;
    }

    /// <summary>
    /// Orders the links of a level so every expanded node gets its turn before the node limit is reached:
    /// per node its links in a fixed order (dependencies first, by kind, root and path), then one link of
    /// each node in rounds.
    /// </summary>
    private static IEnumerable<GraphLink> Interleave(List<GraphLink> links)
    {
        var queues = links
            .GroupBy(l => l.Anchor.Order)
            .OrderBy(g => g.Key)
            .Select(g => new Queue<GraphLink>(g
                .OrderBy(l => l.Incoming)
                .ThenBy(l => KindRank(l.Kind))
                .ThenBy(l => l.Other.Root.Index)
                .ThenBy(l => l.Other.Path, StringComparer.Ordinal)
                .ThenBy(l => l.Line)
                .ThenBy(l => l.Target, StringComparer.Ordinal)))
            .ToList();
        while (queues.Count > 0)
        {
            foreach (var queue in queues) yield return queue.Dequeue();
            queues.RemoveAll(q => q.Count == 0);
        }
    }

    private static int KindRank(string kind) => kind switch
    {
        CodeEdgeKinds.Implements => 0,
        CodeEdgeKinds.Inherits => 1,
        CodeEdgeKinds.Imports => 2,
        CodeEdgeKinds.References => 3,
        CodeEdgeKinds.Calls => 4,
        _ => 5
    };

    /// <summary>The declaration a file is shown as when nothing more specific is known: its first type, else its first declaration.</summary>
    private static GraphSymbolRow? MainDeclaration(List<GraphSymbolRow> topLevel) =>
        topLevel.FirstOrDefault(s => s.Kind is "class" or "interface" or "record" or "struct" or "enum" or "type") ?? topLevel.FirstOrDefault();

    private CodeGraphResult Result(string label, IReadOnlyList<string> unindexedRoots, CodeGraphTruncation truncated, int depth, int maxNodes)
    {
        var ids = new string[_ordered.Count];
        var byLayer = new Dictionary<string, List<(GraphNode Node, CodeGraphNode Dto)>>(StringComparer.Ordinal);
        foreach (var node in _ordered)
        {
            if (node.Symbol is null && MainDeclaration(node.TopLevel ?? []) is { } main) Show(node, main);
            var layer = _classifier.Classify(node.File.Root.Name, node.File.Path);
            ids[node.Order] = $"{node.File.Root.Name}:{node.File.Path}";
            var dto = new CodeGraphNode(ids[node.Order], node.File.Root.Name, node.File.Path, node.Symbol, node.Kind, node.Line, node.Depth, node.Seed, layer.Rule);
            if (!byLayer.TryGetValue(layer.Layer, out var list)) byLayer[layer.Layer] = list = [];
            list.Add((node, dto));
        }

        var layers = CodeLayers.Ordered
            .Where(byLayer.ContainsKey)
            .Select(id => new CodeGraphLayer(
                id,
                CodeLayers.Label(id),
                byLayer[id]
                    .OrderBy(n => n.Node.Depth)
                    .ThenBy(n => n.Node.File.Root.Index)
                    .ThenBy(n => n.Node.File.Path, StringComparer.Ordinal)
                    .Select(n => n.Dto)
                    .ToList()))
            .ToList();

        var edges = _edges
            .Select(e => new CodeGraphEdge(
                ids[e.Key.From],
                ids[e.Key.To],
                e.Key.Kind,
                _ordered[e.Key.From].File.Root != _ordered[e.Key.To].File.Root,
                e.Value.Target,
                e.Value.Line))
            .OrderBy(e => e.From, StringComparer.Ordinal)
            .ThenBy(e => e.To, StringComparer.Ordinal)
            .ThenBy(e => e.Kind, StringComparer.Ordinal)
            .ToList();

        return new CodeGraphResult(label, true, unindexedRoots, layers, edges, truncated, depth, maxNodes);
    }
}
