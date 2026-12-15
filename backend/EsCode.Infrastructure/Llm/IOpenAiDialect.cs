namespace EsCode.Infrastructure.Llm;

/// <summary>Provider-specific deviations from the plain OpenAI chat-completions request shape.</summary>
public interface IOpenAiDialect
{
    string Name { get; }

    /// <summary>Whether the first request may carry <c>stream_options</c>.</summary>
    bool SupportsStreamOptions { get; }

    /// <summary>Whether <c>response_format: {"type":"json_object"}</c> may be sent (rejections fall back without it).</summary>
    bool SupportsJsonResponseFormat { get; }

    /// <summary>Turns the configured base URL into the root that <c>/chat/completions</c> and <c>/models</c> hang off.</summary>
    string ResolveApiRoot(string? baseUrl);

    /// <summary>Maps a stored or discovered model id to the id the endpoint expects.</summary>
    string NormalizeModelId(string modelId);

    /// <summary>Adapts a tool's JSON Schema to what the provider accepts.</summary>
    object SanitizeToolSchema(object schema);
}
