using System.Text.RegularExpressions;
using EsCode.Application.Models;
using Microsoft.Extensions.Logging;

namespace EsCode.Infrastructure.Llm;

/// <summary>
/// One structured warning per failed provider call: provider, model, error kind, HTTP status, attempt, elapsed
/// time and the provider's message cut to <see cref="MaxMessageLength"/> characters. The request (headers, API
/// key, body, prompt or file content) is never passed in, and key-shaped tokens in the provider's own message
/// are masked as a second line of defence.
/// </summary>
internal static partial class LlmFailureLog
{
    public const int MaxMessageLength = 300;

    // sk-... (OpenAI/Anthropic style), sk_... (LCW GPT; not inside a word such as "task_"), AIza... (Google API
    // keys), "Bearer <token>".
    [GeneratedRegex(@"(sk-[A-Za-z0-9_\-]{8,}|(?<![A-Za-z0-9_])sk_[A-Za-z0-9_\-]{8,}|AIza[0-9A-Za-z_\-]{20,}|Bearer\s+[A-Za-z0-9._\-~+/]+=*)")]
    private static partial Regex SecretLike();

    public static void Write(ILogger logger, LlmCallContext context, LlmApiException error, int attempt, long elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Warning)) return;

        logger.LogWarning(
            "LLM call failed: provider {ProviderId}, model {ModelId}, kind {ErrorKind}, HTTP status {StatusCode}, attempt {Attempt}, elapsed {ElapsedMs} ms: {ProviderMessage}",
            context.ProviderId,
            context.ModelId,
            error.Kind,
            error.StatusCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none",
            attempt,
            elapsedMs,
            Sanitize(error.ProviderMessage));
    }

    /// <summary>Masks key-shaped tokens; nothing else changes.</summary>
    public static string Redact(string? message) => SecretLike().Replace(message ?? string.Empty, "[redacted]");

    /// <summary>Single line, key-shaped tokens masked, at most <see cref="MaxMessageLength"/> characters (+ "...").</summary>
    public static string Sanitize(string? message)
    {
        var text = Redact(message);
        text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= MaxMessageLength ? text : text[..MaxMessageLength] + "...";
    }
}
