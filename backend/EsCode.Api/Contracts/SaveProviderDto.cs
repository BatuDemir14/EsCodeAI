using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record SaveProviderDto(
    LlmProviderConfig Provider,
    string? RawApiKey);
