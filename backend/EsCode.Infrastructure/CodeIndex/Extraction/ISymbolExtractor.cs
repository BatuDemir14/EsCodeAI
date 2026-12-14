namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>Extracts symbols and edges from the files of one language.</summary>
internal interface ISymbolExtractor
{
    /// <summary>Language name stored with the file, e.g. <c>csharp</c>.</summary>
    string Language { get; }

    /// <summary>File extensions handled, lower case with the dot.</summary>
    IReadOnlyCollection<string> Extensions { get; }

    /// <param name="relativePath">Path inside the workspace root, with <c>/</c> separators.</param>
    /// <param name="text">File content (untrusted).</param>
    FileExtraction Extract(string relativePath, string text);
}
