namespace EsCode.Application.Models.Observability;

/// <summary>
/// What one model request carried, split into its parts. Only token counts and short hashes are kept, never
/// the text itself.
/// </summary>
/// <param name="Components">Parts in the order they appear in the request; parts without tokens are left out.</param>
/// <param name="TotalTokens">Sum of <paramref name="Components"/>.</param>
/// <param name="EstimatedTokens">The same request measured with the app's estimator, before any scaling.</param>
/// <param name="ReportedTokens">Input tokens the provider reported for the request; null when it reported none.</param>
/// <param name="ContextLimitTokens">Input budget of the model for this turn.</param>
/// <param name="Hashes">
/// Short SHA-256 prefixes of the stable system prompt, the per-turn system text, the tool definitions and the
/// earlier messages: a changed hash between two turns explains a prompt cache miss.
/// </param>
public sealed record ContextBreakdown(
    IReadOnlyList<ContextComponent> Components,
    int TotalTokens,
    int EstimatedTokens,
    int? ReportedTokens,
    int ContextLimitTokens,
    IReadOnlyDictionary<string, string> Hashes)
{
    public int CacheableTokens => Components.Where(c => c.Cacheable).Sum(c => c.Tokens);

    public int PerTurnTokens => TotalTokens - CacheableTokens;
}
