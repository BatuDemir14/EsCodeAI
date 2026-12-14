using EsCode.Application.Models;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// Why a command line is not plainly safe: it deletes, moves or overwrites files, changes database data, or could not
/// be fully understood. <see cref="Level"/> says how it is handled.
/// </summary>
/// <param name="Hits">The rules that fired, one entry per rule with every command that triggered it.</param>
/// <param name="Recursive">True for a recursive or wildcard deletion (or one that sweeps the whole tree, such as <c>git clean</c>): the approval card warns prominently.</param>
public sealed record DestructiveCommandVerdict(IReadOnlyList<GuardRuleHit> Hits, bool Recursive)
{
    /// <summary>The prominent warning shown for <see cref="Recursive"/>, in Turkish.</summary>
    public const string RecursiveWarning =
        "DİKKAT: Bu komut klasörleri özyinelemeli olarak ya da joker karakterle (*) toplu siler/değiştirir. Geri alınamayabilir.";

    /// <summary>The prominent warning shown for an UPDATE without a (real) WHERE clause.</summary>
    public const string UnboundedWarning = "DİKKAT: Bu komut WHERE koşulu olmadan tablodaki tüm satırları değiştirir.";

    public string RuleCodes => string.Join(", ", Hits.Select(h => h.Rule));

    /// <summary>
    /// <see cref="CommandGuardLevel.Forbid"/> when a forbidden database statement is present; <see cref="CommandGuardLevel.Inform"/>
    /// when the only finding is an ordinary data change (<c>sql-write</c>); otherwise <see cref="CommandGuardLevel.Ask"/>.
    /// </summary>
    public CommandGuardLevel Level =>
        Hits.Any(h => h.Rule == "sql-forbidden") ? CommandGuardLevel.Forbid
        : Hits.All(h => h.Rule == "sql-write") ? CommandGuardLevel.Inform
        : CommandGuardLevel.Ask;

    /// <summary>The prominent warning for the approval card, or null.</summary>
    public string? Warning =>
        string.Join(" ", new[]
        {
            Recursive ? RecursiveWarning : null,
            Hits.Any(h => h.Rule == "sql-unbounded-write") ? UnboundedWarning : null
        }.Where(w => w is not null)) is { Length: > 0 } text ? text : null;

    /// <summary>
    /// True when nothing was found to delete for certain, but the classifier could not fully understand the line
    /// (fail closed): it is asked about like a deletion, and the reason is shown.
    /// </summary>
    public bool IsUnsureOnly => Hits.All(h => h.Rule == "terminal-unsure");
}
