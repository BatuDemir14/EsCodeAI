namespace EsCode.Application.Models.Observability;

/// <summary>One retry the LLM client made inside a model call: the attempt that followed, the wait and the error kind.</summary>
public sealed record RetryTrace(int Attempt, int MaxAttempts, double DelaySeconds, string ErrorKind);
