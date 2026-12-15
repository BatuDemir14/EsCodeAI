namespace EsCode.Infrastructure.Llm;

/// <summary>
/// Decides from a 400 response body which degraded request shape, if any, is worth trying. Anything that
/// matches neither rule is a real error and must surface instead of being hidden behind a fallback.
/// </summary>
public static class OpenAiFallbackRules
{
    private static readonly string[] ToolSubjects = ["tool", "function calling", "function_call", "functions"];

    private static readonly string[] UnsupportedMarkers =
    [
        "not support",
        "unsupported",
        "not supported",
        "unrecognized",
        "unknown field",
        "unknown parameter",
        "unknown argument",
        "extra inputs are not permitted",
        "extra fields not permitted",
        "extra_forbidden",
        "not permitted",
        "tool choice requires"
    ];

    /// <summary>Fallback 1: strict local servers (LM Studio, Ollama...) that reject <c>stream_options</c>.</summary>
    public static bool IsStreamOptionsRejection(string body) =>
        body.Contains("stream_options", StringComparison.OrdinalIgnoreCase);

    /// <summary>A model or endpoint that does not take <c>response_format</c> (JSON mode).</summary>
    public static bool IsResponseFormatRejection(string body) =>
        body.Contains("response_format", StringComparison.OrdinalIgnoreCase) ||
        body.Contains("json_object", StringComparison.OrdinalIgnoreCase) ||
        body.Contains("json mode", StringComparison.OrdinalIgnoreCase);

    /// <summary>Fallback 2: the model or endpoint says it cannot do native tool/function calling.</summary>
    public static bool IsToolsUnsupported(string body) =>
        ToolSubjects.Any(s => body.Contains(s, StringComparison.OrdinalIgnoreCase)) &&
        UnsupportedMarkers.Any(m => body.Contains(m, StringComparison.OrdinalIgnoreCase));
}
