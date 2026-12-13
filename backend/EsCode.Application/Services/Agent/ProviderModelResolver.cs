using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent;

public sealed class ProviderModelResolver : IProviderModelResolver
{
    private readonly ISettingsService _settingsService;

    public ProviderModelResolver(ISettingsService settingsService) => _settingsService = settingsService;

    public async Task<(LlmProviderConfig Provider, string ApiKey, string ModelId)> ResolveAsync(
        string? providerId,
        string? modelId,
        AppSettings settings,
        CancellationToken ct = default)
    {
        var providers = (await _settingsService.GetProvidersAsync(ct)).Where(p => p.IsEnabled).ToList();
        if (providers.Count == 0)
        {
            throw new InvalidOperationException("No enabled LLM providers configured. Add or enable a provider in Model Studio.");
        }

        LlmProviderConfig? provider = null;
        if (!string.IsNullOrWhiteSpace(providerId))
        {
            provider = providers.FirstOrDefault(p => p.Id == providerId);
        }
        if (provider is null && !string.IsNullOrWhiteSpace(modelId))
        {
            provider = providers.FirstOrDefault(p =>
                string.Equals(p.DefaultModel, modelId, StringComparison.OrdinalIgnoreCase) ||
                p.Models.Any(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase)));
        }
        provider ??= providers.FirstOrDefault(p => p.Id == settings.DefaultProviderId) ?? providers[0];

        var resolvedModel = !string.IsNullOrWhiteSpace(modelId)
            ? modelId!
            : (!string.IsNullOrWhiteSpace(provider.DefaultModel) ? provider.DefaultModel : settings.DefaultModelId);

        var apiKey = await _settingsService.GetDecryptedApiKeyAsync(provider.Id, ct);
        return (provider, apiKey, resolvedModel);
    }
}
