using EsCode.Application.Interfaces;
using EsCode.Domain.Enums;

namespace EsCode.Benchmarks.Running;

/// <summary>Hands out the run's model client wrapped in a <see cref="MeteredLlmClient"/>.</summary>
public sealed class MeteredLlmClientFactory : ILlmClientFactory
{
    private readonly Func<LlmProviderKind, ILlmClient> _resolve;
    private readonly RunLimitsMonitor _monitor;

    public MeteredLlmClientFactory(Func<LlmProviderKind, ILlmClient> resolve, RunLimitsMonitor monitor)
    {
        _resolve = resolve;
        _monitor = monitor;
    }

    public ILlmClient CreateClient(LlmProviderKind kind) => new MeteredLlmClient(_resolve(kind), _monitor);
}
