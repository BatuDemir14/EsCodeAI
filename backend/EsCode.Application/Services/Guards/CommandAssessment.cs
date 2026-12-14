using EsCode.Application.Models;

namespace EsCode.Application.Services.Guards;

/// <summary>The outcome of <see cref="CommandGuard.Assess"/>: the handling level, the rules that fired and a prominent warning, if any.</summary>
public sealed record CommandAssessment(CommandSafety Level, IReadOnlyList<GuardRuleHit> Hits, string? Warning)
{
    public string RuleCodes => string.Join(", ", Hits.Select(h => h.Rule));
}
