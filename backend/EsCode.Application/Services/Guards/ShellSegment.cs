namespace EsCode.Application.Services.Guards;

/// <summary>
/// One simple command of a command line: the words between separators (<c>;</c>, <c>&amp;&amp;</c>, <c>||</c>,
/// <c>|</c>, <c>&amp;</c>, line breaks, parentheses), its output redirections and where its standard input comes from.
/// </summary>
/// <param name="StdinText">Text fed on stdin by a here-document (<c>&lt;&lt;EOF</c>) or here-string (<c>&lt;&lt;&lt;'…'</c>).</param>
/// <param name="InputFile">File fed on stdin (<c>&lt; file</c>).</param>
/// <param name="PipeSource">Index of the segment piped into this one (<c>a | b</c>), resolved into <paramref name="PipedFrom"/>.</param>
/// <param name="PipedFrom">The command whose output is this command's input.</param>
public sealed record ShellSegment(
    IReadOnlyList<ShellWord> Words,
    IReadOnlyList<ShellRedirect> Redirects,
    string RawText,
    string? StdinText = null,
    ShellWord? InputFile = null,
    int? PipeSource = null,
    ShellSegment? PipedFrom = null);
