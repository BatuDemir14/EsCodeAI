namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>
/// Finds the files a text query starts from. A file matches a token through the name of one of its
/// declarations or through its path. Files matching the most tokens win, then the better match: a name equal
/// to the token, then a name starting or ending with it, then one containing it, then a path match.
/// </summary>
internal static class GraphSeedFinder
{
    private const int SymbolCandidates = 600;
    private const int FileCandidates = 300;

    /// <param name="more">True when more files matched than <paramref name="maxSeeds"/>.</param>
    public static List<GraphSeed> Find(IReadOnlyList<GraphRoot> roots, string? text, int maxSeeds, out bool more)
    {
        more = false;
        var tokens = GraphQueryText.Tokens(text);
        if (tokens.Count == 0) return [];

        var patterns = tokens
            .SelectMany(GraphQueryText.Variants)
            .Select(v => "%" + CodeGraphReader.EscapeLike(v) + "%")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var candidates = new List<GraphSeed>();
        foreach (var root in roots)
        {
            var files = new Dictionary<long, Candidate>();
            Candidate For(long fileId, string path, string language)
            {
                if (!files.TryGetValue(fileId, out var candidate))
                {
                    candidate = new Candidate(new GraphFileRef(root, fileId, path, language), tokens.Count);
                    files[fileId] = candidate;
                }

                return candidate;
            }

            foreach (var symbol in root.Reader.MatchSymbols(patterns, SymbolCandidates))
            {
                For(symbol.FileId, symbol.Path, symbol.Language).AddSymbol(symbol, tokens);
            }

            foreach (var file in root.Reader.MatchFiles(patterns, FileCandidates))
            {
                For(file.FileId, file.Path, file.Language).AddPath(tokens);
            }

            candidates.AddRange(files.Values.Select(c => c.ToSeed()).Where(s => s.TokensMatched > 0));
        }

        if (candidates.Count == 0) return [];

        int best = candidates.Max(c => c.TokensMatched);
        var ranked = candidates
            .Where(c => c.TokensMatched == best)
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.File.Root.Index)
            .ThenBy(c => c.File.Path, StringComparer.Ordinal)
            .ToList();
        more = ranked.Count > maxSeeds;
        return ranked.Take(maxSeeds).ToList();
    }

    private static int NameScore(string name, string token)
    {
        int at = GraphQueryText.IndexOf(name, token);
        if (at < 0) return 0;
        if (name.Length == token.Length) return 100;
        if (at == 0) return 70;
        return at + token.Length == name.Length ? 60 : 50;
    }

    /// <summary>What one file collected from the matching declarations and its own path.</summary>
    private sealed class Candidate
    {
        private readonly GraphFileRef _file;
        private readonly int[] _nameScores;
        private readonly int[] _pathScores;
        private readonly List<(GraphSymbolRow Symbol, int Score)> _symbols = [];

        public Candidate(GraphFileRef file, int tokenCount)
        {
            _file = file;
            _nameScores = new int[tokenCount];
            _pathScores = new int[tokenCount];
        }

        public void AddSymbol(GraphSymbolRow symbol, List<string> tokens)
        {
            int total = 0;
            for (int i = 0; i < tokens.Count; i++)
            {
                int score = NameScore(symbol.Name, tokens[i]);
                if (score == 0) continue;
                if (!symbol.TopLevel) score /= 2;
                total += score;
                _nameScores[i] = Math.Max(_nameScores[i], score);
            }

            if (total > 0) _symbols.Add((symbol, total));
        }

        public void AddPath(List<string> tokens)
        {
            var path = _file.Path;
            int slash = path.LastIndexOf('/');
            var fileName = path[(slash + 1)..];
            int dot = fileName.IndexOf('.');
            var stem = dot > 0 ? fileName[..dot] : fileName;
            for (int i = 0; i < tokens.Count; i++)
            {
                int score = stem.Length == tokens[i].Length && GraphQueryText.Matches(stem, tokens[i]) ? 40
                    : GraphQueryText.Matches(fileName, tokens[i]) ? 25
                    : GraphQueryText.Matches(path, tokens[i]) ? 10
                    : 0;
                _pathScores[i] = Math.Max(_pathScores[i], score);
            }
        }

        public GraphSeed ToSeed()
        {
            int matched = 0;
            int score = 0;
            for (int i = 0; i < _nameScores.Length; i++)
            {
                if (_nameScores[i] > 0 || _pathScores[i] > 0) matched++;
                score += _nameScores[i] + _pathScores[i];
            }

            var symbols = _symbols
                .OrderByDescending(s => s.Score)
                .ThenBy(s => s.Symbol.StartLine)
                .Select(s => s.Symbol)
                .ToList();
            return new GraphSeed(_file, matched, score, symbols);
        }
    }
}
