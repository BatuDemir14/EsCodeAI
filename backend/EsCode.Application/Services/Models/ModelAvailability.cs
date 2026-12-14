using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Models;

/// <summary>
/// Which model a turn really uses: a model id that the provider's known list does not contain (a stale
/// settings default such as <c>models/gemini-3.6-flash</c>), or one marked unavailable after a 404, is replaced
/// by the provider's default model when that one is usable, with a notice that names both.
/// </summary>
public static class ModelAvailability
{
    private const int MaxReasonLength = 300;

    /// <summary>
    /// Returns the model id to call. Local providers (whose list is often incomplete: any model loaded in the
    /// server works) and providers without a known list are trusted as they are.
    /// </summary>
    public static string ResolveUsableModel(LlmProviderConfig provider, string modelId, ICollection<string> notices)
    {
        if (provider.IsLocal || provider.Models.Count == 0 || string.IsNullOrWhiteSpace(modelId)) return modelId;

        var requested = Find(provider, modelId);
        if (requested is { IsUnavailable: false }) return modelId;

        var fallback = Find(provider, provider.DefaultModel);
        if (fallback is null || fallback.IsUnavailable || SameId(fallback.Id, modelId)) return modelId;

        notices.Add(requested is null
            ? $"'{modelId}' modeli {provider.Name} model listesinde yok; varsayılan model '{fallback.Id}' ile devam edildi. Model Studio'da listeyi yenileyebilirsiniz."
            : $"'{modelId}' modeli kullanılamıyor olarak işaretli; varsayılan model '{fallback.Id}' ile devam edildi.");
        return fallback.Id;
    }

    /// <summary>Marks a listed model unavailable; false when the model is not in the provider's list.</summary>
    public static bool MarkUnavailable(LlmProviderConfig provider, string modelId, string? providerMessage)
    {
        var model = Find(provider, modelId);
        if (model is null) return false;

        var reason = (providerMessage ?? string.Empty).Trim();
        model.IsUnavailable = true;
        model.UnavailableReason = reason.Length <= MaxReasonLength ? reason : reason[..MaxReasonLength] + "...";
        return true;
    }

    private static LlmModelInfo? Find(LlmProviderConfig provider, string? modelId) =>
        string.IsNullOrWhiteSpace(modelId) ? null : provider.Models.FirstOrDefault(m => SameId(m.Id, modelId));

    /// <summary>Gemini lists ids as "models/x" and calls them "x"; both spellings name the same model.</summary>
    private static bool SameId(string a, string b) =>
        string.Equals(StripResourcePrefix(a), StripResourcePrefix(b), StringComparison.OrdinalIgnoreCase);

    private static string StripResourcePrefix(string id)
    {
        var trimmed = id.Trim();
        return trimmed.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? trimmed["models/".Length..] : trimmed;
    }
}
