namespace EsCode.Infrastructure.Llm;

/// <summary>Plain OpenAI-compatible servers (OpenAI, LM Studio, Ollama, vLLM...): the request is sent unchanged.</summary>
public sealed class DefaultOpenAiDialect : IOpenAiDialect
{
    public string Name => "openai";

    public bool SupportsStreamOptions => true;

    /// <summary>
    /// Off: LM Studio accepts only <c>json_schema</c> and some local servers reject the field outright, so plain
    /// servers rely on the prompt alone.
    /// </summary>
    public bool SupportsJsonResponseFormat => false;

    /// <summary>Appends <c>/v1</c> unless the URL already names an API version or an <c>/api/</c> path.</summary>
    public string ResolveApiRoot(string? baseUrl)
    {
        var trimmed = (baseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (!trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.Contains("/v1/", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.Contains("/api/", StringComparison.OrdinalIgnoreCase))
        {
            trimmed += "/v1";
        }
        return trimmed;
    }

    public string NormalizeModelId(string modelId) => modelId;

    public object SanitizeToolSchema(object schema) => schema;
}
