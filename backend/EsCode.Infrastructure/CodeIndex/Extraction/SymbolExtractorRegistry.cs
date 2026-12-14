namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>
/// Picks the extractor for a file. Files of no known language get a file-level record only. When a
/// tree-sitter grammar cannot be loaded (missing native library), the file is extracted with the regex
/// fallback instead of failing the whole index, and <see cref="LastGrammarFailure"/> says why.
/// </summary>
internal sealed class SymbolExtractorRegistry
{
    private readonly Dictionary<string, ISymbolExtractor> _byExtension = new(StringComparer.OrdinalIgnoreCase);

    public SymbolExtractorRegistry(IEnumerable<ISymbolExtractor> extractors)
    {
        foreach (var extractor in extractors)
        {
            foreach (var extension in extractor.Extensions)
            {
                _byExtension[extension] = extractor;
            }
        }
    }

    /// <summary>
    /// Largest text handed to tree-sitter. The binding offers no parse timeout and pathological input (deeply
    /// nested brackets) can take many seconds per megabyte, so bigger files (rare, usually generated) are
    /// extracted with the regex fallback instead.
    /// </summary>
    public const int MaxTreeSitterChars = 256 * 1024;

    /// <summary>The message of the last grammar load failure, or null when every grammar loaded.</summary>
    public string? LastGrammarFailure { get; private set; }

    public static SymbolExtractorRegistry CreateDefault() => new(
    [
        new CSharpSymbolExtractor(),
        TypeScriptSymbolExtractor.TypeScript(),
        TypeScriptSymbolExtractor.JavaScript(),
        new PythonSymbolExtractor(),
        new RegexSymbolExtractor()
    ]);

    public string LanguageOf(string relativePath) =>
        _byExtension.TryGetValue(Path.GetExtension(relativePath), out var extractor) ? extractor.Language : "other";

    public FileExtraction Extract(string relativePath, string text)
    {
        if (!_byExtension.TryGetValue(Path.GetExtension(relativePath), out var extractor))
        {
            return FileExtraction.FileOnly("other");
        }

        if (text.Length > MaxTreeSitterChars && extractor is TreeSitterSymbolExtractor)
        {
            return new RegexSymbolExtractor(extractor.Language).Extract(relativePath, text);
        }

        try
        {
            return extractor.Extract(relativePath, text);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException or InvalidOperationException or ArgumentException)
        {
            LastGrammarFailure = $"{extractor.Language}: {ex.GetType().Name}: {ex.Message}";
            return new RegexSymbolExtractor(extractor.Language).Extract(relativePath, text);
        }
    }
}
