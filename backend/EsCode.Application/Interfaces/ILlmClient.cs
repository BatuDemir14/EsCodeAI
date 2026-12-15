using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface ILlmClient
{
    LlmProviderKind SupportedKind { get; }
    IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(LlmCompletionRequest request, CancellationToken ct = default);
    Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default);
    Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default);
}
