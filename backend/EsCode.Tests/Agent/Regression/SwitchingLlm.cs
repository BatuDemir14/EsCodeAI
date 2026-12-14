using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>Lets one test host run many turns, each against a different scripted model.</summary>
public sealed class SwitchingLlm : ILlmClient
{
    public ILlmClient? Current { get; set; }

    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    public IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(LlmCompletionRequest request, CancellationToken ct = default) =>
        (Current ?? throw new InvalidOperationException("No scripted model selected.")).StreamChatAsync(request, ct);

    public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
        Task.FromResult(new List<LlmModelInfo>());

    public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
        Task.FromResult((true, "Mock OK", 1L));
}
