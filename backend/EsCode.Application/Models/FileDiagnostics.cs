namespace EsCode.Application.Models;

/// <summary>Diagnostics of one file; <paramref name="Path"/> is relative to its root, with forward slashes.</summary>
public sealed record FileDiagnostics(string Path, IReadOnlyList<DiagnosticEntry> Diagnostics);
