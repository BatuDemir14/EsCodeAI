namespace EsCode.Application.Services.Guards;

/// <summary>
/// One simple command of a command line: the words between separators (<c>;</c>, <c>&amp;&amp;</c>, <c>||</c>,
/// <c>|</c>, <c>&amp;</c>, line breaks, parentheses) and its output redirections.
/// </summary>
public sealed record ShellSegment(IReadOnlyList<ShellWord> Words, IReadOnlyList<ShellRedirect> Redirects, string RawText);
