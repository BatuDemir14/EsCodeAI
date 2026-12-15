using EsCode.Infrastructure.CodeIndex.Extraction;

namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>
/// Turns import edges into files. Inside a root the stored key decides (the same matching the index uses).
/// Between roots three heuristics apply, none of which runs a compiler or reads build configuration:
/// a relative script import that leaves its root is resolved against the folders of the other roots; a
/// package import (<c>pkg</c>, <c>pkg/sub</c>) is matched to the root whose <c>package.json</c> has that
/// name; a Python module import no file of its own root answers is looked up in the other roots.
/// Everything is resolved on demand for the files a query touches, never for a whole index.
/// </summary>
internal sealed class GraphImportResolver
{
    private static readonly string[] PackageEntryKeys = ["index", "src/index", "src/main"];
    private static readonly string[] BuildOutputFolders = ["dist", "lib", "build", "out"];

    private readonly IReadOnlyList<GraphRoot> _roots;
    private readonly Dictionary<(int Root, string Key), GraphFileRef?> _byKey = [];
    private readonly Dictionary<(int Root, string Directory, string Specifier), GraphFileRef?> _leaving = [];
    private Dictionary<(int Root, string Key), List<GraphEdgeRow>>[]? _relativeArrivals;

    public GraphImportResolver(IReadOnlyList<GraphRoot> roots)
    {
        _roots = roots;
    }

    /// <summary>Resolves the path keys of a root in one go, so <see cref="Resolve"/> answers them from memory.</summary>
    public void Preload(GraphRoot root, IEnumerable<string> keys)
    {
        var missing = keys
            .Where(k => !k.StartsWith(ImportPaths.PythonPrefix, StringComparison.Ordinal) && !_byKey.ContainsKey((root.Index, k)))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (missing.Count == 0) return;

        var found = root.Reader.FilesByPath(missing.SelectMany(ImportPaths.PathsAnswering).Distinct(StringComparer.Ordinal).ToList())
            .ToDictionary(f => f.Path, StringComparer.Ordinal);
        foreach (var key in missing)
        {
            var path = ImportPaths.PathsAnswering(key).FirstOrDefault(found.ContainsKey);
            _byKey[(root.Index, key)] = path is null ? null : Ref(root, found[path]);
        }
    }

    /// <summary>The file an import edge of <paramref name="root"/> names, or null when no indexed file does.</summary>
    public GraphFileRef? Resolve(GraphRoot root, GraphEdgeRow import)
    {
        if (import.TargetPath is null) return ResolveLeaving(root, import);

        var key = import.TargetPath;
        if (_byKey.TryGetValue((root.Index, key), out var known)) return known;

        if (!key.StartsWith(ImportPaths.PythonPrefix, StringComparison.Ordinal))
        {
            Preload(root, [key]);
            return _byKey[(root.Index, key)];
        }

        var module = key[ImportPaths.PythonPrefix.Length..];
        var resolved = PythonModule(root, module) ?? _roots.Where(r => r != root).Select(r => PythonModule(r, module)).FirstOrDefault(f => f is not null);
        _byKey[(root.Index, key)] = resolved;
        return resolved;
    }

    /// <summary>Import edges, from any root, that resolve to one of the files; a few queries per root for all of them.</summary>
    public List<(GraphFileRef File, GraphFileRef Source, GraphEdgeRow Edge)> ImportersOf(IReadOnlyList<GraphFileRef> files)
    {
        var wanted = new Dictionary<(int Root, long FileId), GraphFileRef>();
        foreach (var file in files) wanted[file.Key] = file;
        var importers = new List<(GraphFileRef, GraphFileRef, GraphEdgeRow)>();
        var seen = new HashSet<(int Root, long FileId, int Line, string Target, (int Root, long FileId) File)>();

        void AddVerified(GraphRoot root, IEnumerable<GraphEdgeRow> edges)
        {
            foreach (var edge in edges)
            {
                if (Resolve(root, edge) is not { } target || !wanted.TryGetValue(target.Key, out var file)) continue;
                if (!seen.Add((root.Index, edge.FileId, edge.Line, edge.Target, file.Key))) continue;
                importers.Add((file, new GraphFileRef(root, edge.FileId, edge.Path, edge.Language), edge));
            }
        }

        foreach (var root in _roots)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var specifiers = new HashSet<string>(StringComparer.Ordinal);
            var arrivals = new List<GraphEdgeRow>();
            foreach (var file in wanted.Values)
            {
                var answered = ImportPaths.KeysAnsweredBy(file.Path);
                if (file.Root == root)
                {
                    keys.UnionWith(answered);
                    continue;
                }

                var pathKeys = answered.Where(k => !k.StartsWith(ImportPaths.PythonPrefix, StringComparison.Ordinal)).ToList();
                keys.UnionWith(answered.Where(k => k.StartsWith(ImportPaths.PythonPrefix, StringComparison.Ordinal)));
                if (pathKeys.Count == 0) continue;
                if (file.Root.PackageName is { } package) specifiers.UnionWith(PackageSpecifiers(package, pathKeys));
                foreach (var key in pathKeys)
                {
                    if (RelativeArrivals(root).TryGetValue((file.Root.Index, key), out var edges)) arrivals.AddRange(edges);
                }
            }

            if (keys.Count > 0) AddVerified(root, root.Reader.ImportsByKey(keys));
            if (specifiers.Count > 0) AddVerified(root, root.Reader.UnresolvedImportsOf(specifiers));
            AddVerified(root, arrivals);
        }

        return importers;
    }

    private static GraphFileRef Ref(GraphRoot root, GraphFileRow file) => new(root, file.FileId, file.Path, file.Language);

    private static GraphFileRef? PythonModule(GraphRoot root, string module)
    {
        var file = root.Reader.FilesBySuffix(module + ".py", 1).FirstOrDefault()
            ?? root.Reader.FilesBySuffix(module + "/__init__.py", 1).FirstOrDefault();
        return file is null ? null : Ref(root, file);
    }

    private static string DirectoryOf(string path)
    {
        int cut = path.LastIndexOf('/');
        return cut < 0 ? string.Empty : path[..cut];
    }

    /// <summary>An import with no key of its own root: a relative path that leaves the root, or a package of another root.</summary>
    private GraphFileRef? ResolveLeaving(GraphRoot root, GraphEdgeRow edge)
    {
        if (_roots.Count < 2) return null;

        bool relative = edge.Target.StartsWith("../", StringComparison.Ordinal);
        var candidates = relative ? RelativeCandidates(root, edge) : PackageCandidates(root, edge.Target);
        if (candidates.Count == 0) return null;

        var cacheKey = (root.Index, relative ? DirectoryOf(edge.Path) : string.Empty, edge.Target);
        if (_leaving.TryGetValue(cacheKey, out var known)) return known;

        GraphFileRef? resolved = null;
        foreach (var (other, keys) in candidates)
        {
            var paths = keys.SelectMany(ImportPaths.PathsAnswering).Distinct(StringComparer.Ordinal).ToList();
            var found = other.Reader.FilesByPath(paths).ToDictionary(f => f.Path, StringComparer.Ordinal);
            var path = paths.FirstOrDefault(found.ContainsKey);
            if (path is null) continue;
            resolved = Ref(other, found[path]);
            break;
        }

        _leaving[cacheKey] = resolved;
        return resolved;
    }

    /// <summary><c>../../api/src/client</c> seen from its file: the path on disk, then the root that contains it.</summary>
    private List<(GraphRoot Root, IReadOnlyList<string> Keys)> RelativeCandidates(GraphRoot root, GraphEdgeRow edge)
    {
        string full;
        try
        {
            var directory = Path.GetDirectoryName(Path.Combine(root.RealPath, edge.Path.Replace('/', Path.DirectorySeparatorChar))) ?? root.RealPath;
            full = Path.GetFullPath(Path.Combine(directory, edge.Target.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return [];
        }

        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var candidates = new List<(GraphRoot, IReadOnlyList<string>)>();
        foreach (var other in _roots)
        {
            if (other == root) continue;
            var prefix = other.RealPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, comparison)) continue;
            var relative = full[prefix.Length..].Replace(Path.DirectorySeparatorChar, '/');
            candidates.Add((other, [ImportPaths.StripScriptExtension(relative)]));
        }

        return candidates;
    }

    /// <summary><c>pkg</c> is the package's entry file, <c>pkg/sub/path</c> a file below its root or its <c>src</c>.</summary>
    private List<(GraphRoot Root, IReadOnlyList<string> Keys)> PackageCandidates(GraphRoot root, string specifier)
    {
        var candidates = new List<(GraphRoot, IReadOnlyList<string>)>();
        foreach (var other in _roots)
        {
            if (other == root || other.PackageName is not { } package) continue;

            if (specifier == package)
            {
                var keys = new List<string>();
                if (other.PackageEntry is { } entry) keys.AddRange(EntryKeys(entry));
                keys.AddRange(PackageEntryKeys);
                candidates.Add((other, keys));
            }
            else if (specifier.StartsWith(package + "/", StringComparison.Ordinal))
            {
                var sub = ImportPaths.StripScriptExtension(specifier[(package.Length + 1)..].Trim('/'));
                if (sub.Length > 0) candidates.Add((other, [sub, "src/" + sub]));
            }
        }

        return candidates;
    }

    /// <summary>The specifiers another root could import a file of package <paramref name="package"/> by.</summary>
    private static List<string> PackageSpecifiers(string package, List<string> pathKeys)
    {
        var specifiers = new List<string> { package };
        foreach (var key in pathKeys)
        {
            foreach (var sub in key.StartsWith("src/", StringComparison.Ordinal) ? new[] { key, key[4..] } : [key])
            {
                specifiers.Add($"{package}/{sub}");
                specifiers.AddRange(ImportPaths.ScriptFileExtensions.Select(extension => $"{package}/{sub}{extension}"));
            }
        }

        return specifiers;
    }

    /// <summary>
    /// The relative imports of <paramref name="root"/> that leave it, by the root and key they point at.
    /// Read once per query; where each one points is path arithmetic, no lookup.
    /// </summary>
    private Dictionary<(int Root, string Key), List<GraphEdgeRow>> RelativeArrivals(GraphRoot root)
    {
        _relativeArrivals ??= new Dictionary<(int, string), List<GraphEdgeRow>>[_roots.Count];
        if (_relativeArrivals[root.Index] is { } known) return known;

        var arrivals = new Dictionary<(int, string), List<GraphEdgeRow>>();
        foreach (var edge in root.Reader.RelativeImportsLeavingRoot())
        {
            foreach (var (other, keys) in RelativeCandidates(root, edge))
            {
                // The key itself, and the folder it may be the index file of.
                foreach (var key in new[] { keys[0], keys[0] + "/index" })
                {
                    if (!arrivals.TryGetValue((other.Index, key), out var list)) arrivals[(other.Index, key)] = list = [];
                    list.Add(edge);
                }
            }
        }

        _relativeArrivals[root.Index] = arrivals;
        return arrivals;
    }

    /// <summary>The manifest's entry as a key, and its source twin when it points into a build output folder.</summary>
    private static IEnumerable<string> EntryKeys(string entry)
    {
        var path = entry.Replace('\\', '/').TrimStart('.', '/');
        if (path.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase)) path = path[..^5];
        var key = ImportPaths.StripScriptExtension(path);
        if (key.Length == 0) yield break;
        yield return key;

        int slash = key.IndexOf('/');
        if (slash > 0 && BuildOutputFolders.Contains(key[..slash], StringComparer.OrdinalIgnoreCase))
        {
            yield return "src" + key[slash..];
            yield return key[(slash + 1)..];
        }
    }
}
