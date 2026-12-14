namespace EsCode.Application.Services.Guards;

/// <summary>One word of a command segment after quote removal.</summary>
/// <param name="Text">The word with quotes removed and escapes resolved.</param>
/// <param name="Quoted">True when any part of the word was quoted or escaped.</param>
/// <param name="HasGlob">True when an unquoted <c>*</c>, <c>?</c> or <c>[</c> appears (the shell may expand it to many paths).</param>
/// <param name="HasExpansion">True when a variable (<c>$x</c>, <c>%x%</c>, <c>~</c>) or command substitution appears, so the value is unknown.</param>
/// <param name="AltText">
/// In <see cref="ShellDialect.Unknown"/>: the word with backslashes kept literally (a Windows path), when that
/// differs from <paramref name="Text"/>; existence checks consider both readings.
/// </param>
public sealed record ShellWord(string Text, bool Quoted, bool HasGlob, bool HasExpansion, string? AltText = null)
{
    /// <summary>True when the value the shell will use cannot be known from the text.</summary>
    public bool IsUncertain => HasGlob || HasExpansion;

    /// <summary>Every reading of the word a shell could use (one, or two in the unknown dialect).</summary>
    public IEnumerable<string> Readings => AltText is null ? [Text] : [Text, AltText];
}
