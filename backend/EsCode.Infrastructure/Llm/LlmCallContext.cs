namespace EsCode.Infrastructure.Llm;

/// <summary>What a provider call is about, for the failure log line. Never carries keys, headers or content.</summary>
internal sealed record LlmCallContext(string ProviderId, string ModelId);
