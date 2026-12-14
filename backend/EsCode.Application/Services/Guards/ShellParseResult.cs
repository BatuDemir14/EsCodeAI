namespace EsCode.Application.Services.Guards;

/// <summary>
/// A command line split by <see cref="ShellLexer"/>: its simple commands, plus the text of every command
/// substitution (<c>$( … )</c>, backticks) found in it, which the shell also runs.
/// </summary>
/// <param name="Succeeded">False when the line could not be split (unbalanced quotes or parentheses); callers must then assume the worst.</param>
public sealed record ShellParseResult(bool Succeeded, IReadOnlyList<ShellSegment> Segments, IReadOnlyList<string> Substitutions)
{
    public static ShellParseResult Failed { get; } = new(false, [], []);
}
