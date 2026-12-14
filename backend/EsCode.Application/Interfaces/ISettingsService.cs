using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface ISettingsService
{
    Task<AppSettings> GetSettingsAsync(CancellationToken ct = default);
    Task<AppSettings> SaveSettingsAsync(AppSettings settings, CancellationToken ct = default);
    Task<List<LlmProviderConfig>> GetProvidersAsync(CancellationToken ct = default);
    Task<LlmProviderConfig?> GetProviderAsync(string providerId, CancellationToken ct = default);
    Task<LlmProviderConfig> SaveProviderAsync(LlmProviderConfig provider, string? rawApiKey, CancellationToken ct = default);
    Task DeleteProviderAsync(string providerId, CancellationToken ct = default);
    Task<string> GetDecryptedApiKeyAsync(string providerId, CancellationToken ct = default);
}
