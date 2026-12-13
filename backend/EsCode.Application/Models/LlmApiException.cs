namespace EsCode.Application.Models;

/// <summary>A classified failure of a model provider call. <see cref="Exception.Message"/> carries the raw provider detail.</summary>
public sealed class LlmApiException : Exception
{
    public LlmApiException(
        LlmErrorKind kind,
        int? statusCode,
        string providerMessage,
        TimeSpan? retryAfter = null,
        int attempts = 1,
        Exception? innerException = null,
        bool? retryable = null)
        : base(BuildMessage(statusCode, providerMessage), innerException)
    {
        Kind = kind;
        StatusCode = statusCode;
        ProviderMessage = providerMessage;
        RetryAfter = retryAfter;
        Attempts = attempts;
        IsRetryable = retryable ?? kind is LlmErrorKind.RateLimit or LlmErrorKind.Overloaded or LlmErrorKind.Network;
    }

    public LlmErrorKind Kind { get; }

    /// <summary>HTTP status of the provider response; null when no response arrived (network failure).</summary>
    public int? StatusCode { get; }

    /// <summary>How long the provider asked us to wait (Retry-After header or a delay stated in the body).</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>Raw response body or transport error text. Never shown to the user outside the "detail" section.</summary>
    public string ProviderMessage { get; }

    /// <summary>How many times the request was sent before giving up.</summary>
    public int Attempts { get; }

    /// <summary>Transient kinds are retryable unless the thrower opted out (e.g. a first-byte timeout).</summary>
    public bool IsRetryable { get; }

    public LlmApiException WithAttempts(int attempts) =>
        new(Kind, StatusCode, ProviderMessage, RetryAfter, attempts, InnerException, IsRetryable);

    private static string BuildMessage(int? statusCode, string providerMessage) => statusCode.HasValue
        ? $"LLM API Error ({statusCode.Value}): {providerMessage}"
        : $"LLM API Error: {providerMessage}";
}
