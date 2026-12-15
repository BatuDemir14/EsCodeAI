namespace EsCode.Application.Services.Guards;

/// <summary>An output redirection of a command segment (<c>&gt;</c>, <c>&gt;|</c>, <c>2&gt;</c>, <c>&amp;&gt;</c>, <c>*&gt;</c> …).</summary>
/// <param name="Target">The file written to.</param>
/// <param name="Append">True for <c>&gt;&gt;</c> (appends, never truncates).</param>
public sealed record ShellRedirect(ShellWord Target, bool Append);
