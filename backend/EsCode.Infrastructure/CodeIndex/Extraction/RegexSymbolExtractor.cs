using System.Text.RegularExpressions;

namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>
/// Lightweight line-based extraction (declaration keywords only, no edges) for languages without a
/// tree-sitter extractor, and the fallback when a grammar cannot be loaded. This is the pattern the old
/// <c>repo-map.md</c> generator used.
/// </summary>
internal sealed partial class RegexSymbolExtractor : ISymbolExtractor
{
    private const int MaxLines = 20_000;
    private const int MaxLineLength = 400;

    private readonly string _language;

    public RegexSymbolExtractor(string language = "other")
    {
        _language = language;
    }

    public string Language => _language;

    public IReadOnlyCollection<string> Extensions { get; } =
    [
        ".go", ".rs", ".java", ".kt", ".kts", ".swift", ".rb", ".php", ".c", ".h", ".cpp", ".hpp", ".cc",
        ".scala", ".dart", ".lua", ".vue", ".svelte"
    ];

    [GeneratedRegex(
        @"^\s*(?:export\s+(?:default\s+)?)?(?:(?:public|internal|private|protected|pub)\s+)?(?:async\s+)?(?:sealed\s+|static\s+|abstract\s+|final\s+|open\s+|data\s+)?(class|interface|record|struct|enum|function|def|const|func|fn|fun|trait|module)\s+([A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 200)]
    private static partial Regex Declaration();

    public FileExtraction Extract(string relativePath, string text)
    {
        var sink = new ExtractionSink();
        int lineNumber = 0;
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            if (++lineNumber > MaxLines) break;
            if (line.Length is 0 or > MaxLineLength) continue;

            try
            {
                var lineText = line.ToString();
                var match = Declaration().Match(lineText);
                if (match.Success)
                {
                    sink.AddSymbol(match.Groups[2].Value, KindOf(match.Groups[1].Value), null, lineNumber, lineNumber, lineText);
                }
            }
            catch (RegexMatchTimeoutException)
            {
                // A line built to stall the pattern is skipped.
            }
        }

        return new FileExtraction(_language, sink.Symbols, sink.Edges);
    }

    private static string KindOf(string keyword) => keyword switch
    {
        "def" or "func" or "fn" or "fun" or "function" => "function",
        "const" => "variable",
        _ => keyword
    };
}
