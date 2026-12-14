using EsCode.Application.Models;

namespace EsCode.Application.Services.Guards;

/// <summary>Why a command line counts as destructive (it deletes, moves or overwrites files).</summary>
/// <param name="Hits">The rules that fired, one entry per rule with every command that triggered it.</param>
/// <param name="Recursive">True for a recursive or wildcard deletion (or one that sweeps the whole tree, such as <c>git clean</c>): the approval card warns prominently.</param>
public sealed record DestructiveCommandVerdict(IReadOnlyList<GuardRuleHit> Hits, bool Recursive)
{
    /// <summary>The prominent warning shown for <see cref="Recursive"/>, in Turkish.</summary>
    public const string RecursiveWarning =
        "DİKKAT: Bu komut klasörleri özyinelemeli olarak ya da joker karakterle (*) toplu siler/değiştirir. Geri alınamayabilir.";

    public string RuleCodes => string.Join(", ", Hits.Select(h => h.Rule));
}
