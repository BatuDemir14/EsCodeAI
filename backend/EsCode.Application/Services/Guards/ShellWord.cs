namespace EsCode.Application.Services.Guards;

/// <summary>One word of a command segment after quote removal.</summary>
/// <param name="Text">The word with quotes removed and escapes resolved.</param>
/// <param name="Quoted">True when any part of the word was quoted.</param>
/// <param name="HasGlob">True when an unquoted <c>*</c>, <c>?</c> or <c>[</c> appears (the shell may expand it to many paths).</param>
/// <param name="HasExpansion">True when an unquoted or double-quoted variable (<c>$x</c>, <c>%x%</c>, <c>~</c>) or substitution appears, so the value is unknown.</param>
public sealed record ShellWord(string Text, bool Quoted, bool HasGlob, bool HasExpansion)
{
    /// <summary>True when the value the shell will use cannot be known from the text.</summary>
    public bool IsUncertain => HasGlob || HasExpansion;
}
