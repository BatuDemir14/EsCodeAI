using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>Picks the provider, API key and model for a request from the enabled providers.</summary>
public interface IProviderModelResolver
{
    Task<(LlmProviderConfig Provider, string ApiKey, string ModelId)> ResolveAsync(
        string? providerId,
        string? modelId,
        AppSettings settings,
        CancellationToken ct = default);
}
