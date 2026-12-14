namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>
/// A relation found in one file, by name: <paramref name="Source"/> is the enclosing symbol (null at file
/// level), <paramref name="Target"/> the name it points at. For an import that names a file,
/// <paramref name="TargetPath"/> is the key the importing side contributes (see <see cref="ImportPaths"/>).
/// </summary>
internal sealed record ExtractedEdge(
    string Kind,
    string? Source,
    string Target,
    int Line,
    string? TargetPath = null);
