namespace EsCode.Application.Models;

/// <summary>
/// One edge of the code index seen from its source: <paramref name="Kind"/> is <c>calls</c>, <c>references</c>,
/// <c>inherits</c>, <c>implements</c> or <c>imports</c>; <paramref name="FromSymbol"/> is the enclosing symbol, if any.
/// </summary>
public sealed record CodeReferenceInfo(
    string Path,
    int Line,
    string Kind,
    string Target,
    string? FromSymbol);
