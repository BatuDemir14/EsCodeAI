using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// Answers every provider lookup of the agent with the run's <see cref="ModelTarget"/>, so the provider
/// configuration and its key are never read from or written to a database.
/// </summary>
public sealed class FixedProviderResolver : IProviderModelResolver
{
    private readonly ModelTarget _target;

    public FixedProviderResolver(ModelTarget target) => _target = target;

    public Task<(LlmProviderConfig Provider, string ApiKey, string ModelId)> ResolveAsync(
        string? providerId,
        string? modelId,
        AppSettings settings,
        CancellationToken ct = default) =>
        Task.FromResult((_target.Provider, _target.ApiKey, _target.ModelId));
}
