namespace EsCode.Infrastructure.Llm;

/// <summary>Picks the request dialect from the provider's base URL.</summary>
public static class OpenAiDialects
{
    public static readonly IOpenAiDialect Default = new DefaultOpenAiDialect();
    public static readonly IOpenAiDialect Gemini = new GeminiOpenAiDialect();

    public static IOpenAiDialect ForBaseUrl(string? baseUrl) =>
        (baseUrl ?? string.Empty).Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase)
            ? Gemini
            : Default;
}
