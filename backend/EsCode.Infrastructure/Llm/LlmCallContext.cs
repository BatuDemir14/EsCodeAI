namespace EsCode.Infrastructure.Llm;

/// <summary>
/// What a provider call is about (for the failure log line) and its first-byte timeout, when the request sets
/// one. Never carries keys, headers or content.
/// </summary>
internal sealed record LlmCallContext(string ProviderId, string ModelId, TimeSpan? FirstByteTimeout = null);
