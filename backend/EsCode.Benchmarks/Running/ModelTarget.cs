using EsCode.Domain.Entities;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// The model a run talks to. It is held in memory only: the provider is never written to the state database
/// and the API key never leaves this object except in the request to the provider.
/// </summary>
/// <param name="ProviderLabel">What reports show as provider type: <c>scripted</c>, <c>openai-compatible</c> or <c>anthropic</c>.</param>
public sealed record ModelTarget(LlmProviderConfig Provider, string ModelId, string ApiKey, string ProviderLabel)
{
    public const string ScriptedProviderLabel = "scripted";
    public const string ScriptedModelId = "scripted-model";

    /// <summary>The stand-in provider of scripted mode. No request leaves the process.</summary>
    public static ModelTarget Scripted() => new(
        new LlmProviderConfig
        {
            Id = "benchmark-scripted",
            Name = "Benchmark scripted model",
            BaseUrl = "http://127.0.0.1:9/unused",
            IsLocal = true,
            IsEnabled = true,
            DefaultModel = ScriptedModelId,
            Models =
            [
                new LlmModelInfo
                {
                    Id = ScriptedModelId,
                    DisplayName = "Scripted model",
                    ProviderId = "benchmark-scripted",
                    ContextWindow = 128_000,
                    MaxOutputTokens = 8192,
                    SupportsTools = true
                }
            ]
        },
        ScriptedModelId,
        string.Empty,
        ScriptedProviderLabel);
}
