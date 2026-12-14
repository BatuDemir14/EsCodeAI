using System.Globalization;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Llm;

/// <summary>Maps provider HTTP responses and transport failures to <see cref="LlmApiException"/>.</summary>
public static partial class LlmErrorClassifier
{
    private static readonly string[] ContextTooLargeMarkers =
    [
        "context_length_exceeded",
        "context length",
        "context window",
        "maximum context",
        "prompt is too long",
        "too many tokens",
        "exceeds the maximum number of tokens"
    ];

    // Google RetryInfo detail: "retryDelay": "34s" (fractions allowed).
    [GeneratedRegex(@"""retryDelay""\s*:\s*""(?<value>\d+(?:\.\d+)?)\s*(?<unit>ms|s)""", RegexOptions.IgnoreCase)]
    private static partial Regex RetryDelayField();

    // Free text: "Please retry in 82.145387ms." / "retry in 34.07s".
    [GeneratedRegex(@"retry\s+in\s+(?<value>\d+(?:\.\d+)?)\s*(?<unit>ms|s)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RetryInText();

    public static LlmApiException FromResponse(int statusCode, string body, TimeSpan? retryAfterHeader = null)
    {
        var kind = ClassifyStatus(statusCode, body);
        var retryAfter = retryAfterHeader ?? ParseRetryDelay(body);
        return new LlmApiException(kind, statusCode, body, retryAfter);
    }

    /// <summary>A request that produced no HTTP response at all (connection refused, DNS, reset, timeout).</summary>
    public static LlmApiException FromTransportFailure(Exception exception) =>
        new(LlmErrorKind.Network, statusCode: null, exception.Message, innerException: exception);

    public static bool IsTransportFailure(Exception exception) =>
        exception is HttpRequestException or IOException or System.Net.Sockets.SocketException or TimeoutException or OperationCanceledException;

    public static LlmErrorKind ClassifyStatus(int statusCode, string body) => statusCode switch
    {
        429 => LlmErrorKind.RateLimit,
        503 or 529 => LlmErrorKind.Overloaded,
        401 or 403 => LlmErrorKind.Auth,
        413 => LlmErrorKind.ContextTooLarge,
        404 when LooksLikeUnknownModel(body) => LlmErrorKind.ModelUnavailable,
        400 when body.Contains("model_not_found", StringComparison.OrdinalIgnoreCase) => LlmErrorKind.ModelUnavailable,
        400 or 404 or 422 => LooksLikeContextOverflow(body) ? LlmErrorKind.ContextTooLarge : LlmErrorKind.BadRequest,
        _ => LlmErrorKind.Unknown
    };

    public static TimeSpan? ReadRetryAfterHeader(RetryConditionHeaderValue? header, DateTimeOffset now)
    {
        if (header is null) return null;
        if (header.Delta is { } delta) return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        if (header.Date is { } date) return date > now ? date - now : TimeSpan.Zero;
        return null;
    }

    /// <summary>Finds a retry delay stated in an error body (<c>retryDelay</c> field or "retry in Xms/Xs").</summary>
    public static TimeSpan? ParseRetryDelay(string? body)
    {
        if (string.IsNullOrEmpty(body)) return null;

        var match = RetryDelayField().Match(body);
        if (!match.Success) match = RetryInText().Match(body);
        if (!match.Success) return null;

        if (!double.TryParse(match.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        return match.Groups["unit"].Value.Equals("ms", StringComparison.OrdinalIgnoreCase)
            ? TimeSpan.FromMilliseconds(value)
            : TimeSpan.FromSeconds(value);
    }

    /// <summary>
    /// A 404 from a chat endpoint that talks about the model ("models/x is not found", "no longer available to
    /// new users", OpenAI's "model_not_found"). A 404 that does not mention a model is a wrong URL instead.
    /// </summary>
    private static bool LooksLikeUnknownModel(string body) =>
        body.Contains("model", StringComparison.OrdinalIgnoreCase) && !LooksLikeContextOverflow(body);

    private static bool LooksLikeContextOverflow(string body) =>
        ContextTooLargeMarkers.Any(marker => body.Contains(marker, StringComparison.OrdinalIgnoreCase));
}
