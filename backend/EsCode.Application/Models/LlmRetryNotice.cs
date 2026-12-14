namespace EsCode.Application.Models;

/// <summary>Emitted by an LLM client just before it waits and re-sends a request that failed with a transient error.</summary>
/// <param name="Attempt">Number of the attempt that will run after the wait (2 = first retry).</param>
public sealed record LlmRetryNotice(int Attempt, int MaxAttempts, double DelaySeconds, LlmErrorKind Kind);
