namespace EsCode.Application.Models;

/// <summary>
/// One compiler or language-server diagnostic of a file. Positions are 1-based (line and UTF-16 column), as the
/// editor shows them. <paramref name="Message"/> comes from project tooling: it is untrusted text.
/// </summary>
/// <param name="Severity">One of <see cref="DiagnosticSeverities"/>.</param>
public sealed record DiagnosticEntry(
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    string Severity,
    string Message,
    string? Source = null,
    string? Code = null);
