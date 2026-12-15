namespace EsCode.Application.Models.Observability;

/// <summary>A session export in both formats, already redacted.</summary>
/// <param name="FileBaseName">Suggested file name without extension (no path, safe on every OS).</param>
public sealed record SessionExportFiles(string FileBaseName, string Json, string Markdown);
