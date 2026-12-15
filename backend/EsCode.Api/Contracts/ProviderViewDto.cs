using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record ProviderViewDto(
    string Id,
    string Name,
    int Kind,
    string BaseUrl,
    bool HasApiKey,
    string MaskedApiKey,
    bool IsLocal,
    bool IsEnabled,
    string DefaultModel,
    List<LlmModelInfo> Models,
    string? FallbackModel = null,
    bool IsFreeTier = false);
