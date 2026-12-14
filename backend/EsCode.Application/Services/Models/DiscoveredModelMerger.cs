using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Models;

/// <summary>
/// Combines a freshly discovered model list with the stored one: the provider decides which models exist,
/// while what the user entered in Model Studio (prices, edited limits) and what EsCode learned about a model
/// (marked unavailable) survives a refresh. Models without user limits get the documented limits.
/// </summary>
public static class DiscoveredModelMerger
{
    public static List<LlmModelInfo> Merge(IReadOnlyList<LlmModelInfo> stored, IReadOnlyList<LlmModelInfo> discovered)
    {
        var result = new List<LlmModelInfo>(discovered.Count);
        foreach (var fresh in discovered)
        {
            var old = stored.FirstOrDefault(m => string.Equals(m.Id, fresh.Id, StringComparison.OrdinalIgnoreCase));
            if (old is not null)
            {
                fresh.InputPricePerMTok = old.InputPricePerMTok;
                fresh.OutputPricePerMTok = old.OutputPricePerMTok;
                fresh.CachedInputPricePerMTok = old.CachedInputPricePerMTok;
                fresh.CacheWriteInputPricePerMTok = old.CacheWriteInputPricePerMTok;
                // A model can stay listed for everybody and still answer 404 for this account.
                fresh.IsUnavailable = old.IsUnavailable;
                fresh.UnavailableReason = old.UnavailableReason;
                if (old.LimitsUserSet)
                {
                    fresh.ContextWindow = old.ContextWindow;
                    fresh.MaxOutputTokens = old.MaxOutputTokens;
                    fresh.LimitsUserSet = true;
                }
            }

            KnownModelLimits.ApplyTo(fresh);
            result.Add(fresh);
        }
        return result;
    }
}
