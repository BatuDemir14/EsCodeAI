namespace EsCode.Application.Models;

/// <summary>Payload of the <c>retrying</c> SSE event.</summary>
/// <param name="Attempt">Number of the attempt that starts after the wait.</param>
/// <param name="Kind">Name of the <see cref="LlmErrorKind"/> value that caused the retry.</param>
public sealed record AgentRetryInfo(int Attempt, int MaxAttempts, double DelaySeconds, string Kind);
