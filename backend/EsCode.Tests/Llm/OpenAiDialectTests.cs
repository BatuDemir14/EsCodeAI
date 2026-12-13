using System.Text.Json;
using EsCode.Infrastructure.Llm;

namespace EsCode.Tests.Llm;

public sealed class OpenAiDialectTests
{
    [Theory]
    [InlineData("models/gemini-x", "gemini-x")]
    [InlineData("Models/gemini-3.5-flash", "gemini-3.5-flash")]
    [InlineData("  models/gemini-x ", "gemini-x")]
    [InlineData("gemini-x", "gemini-x")] // no prefix: unchanged
    [InlineData("tunedModels/my-model", "tunedModels/my-model")]
    public void Gemini_StripsTheModelsResourcePrefix(string input, string expected)
        => Assert.Equal(expected, OpenAiDialects.Gemini.NormalizeModelId(input));

    [Theory]
    [InlineData("models/gemini-x")]
    [InlineData("publisher/model-name")]
    [InlineData("gpt-4o")]
    public void Default_NeverTouchesTheModelId(string id)
        => Assert.Equal(id, OpenAiDialects.Default.NormalizeModelId(id));

    [Theory]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/openai", "gemini")]
    [InlineData("https://GenerativeLanguage.googleapis.com/v1beta/openai/", "gemini")]
    [InlineData("http://localhost:1234/v1", "openai")]
    [InlineData("https://api.openai.com/v1", "openai")]
    [InlineData(null, "openai")]
    public void Dialect_IsChosenFromTheBaseUrl(string? baseUrl, string expected)
        => Assert.Equal(expected, OpenAiDialects.ForBaseUrl(baseUrl).Name);

    [Theory]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/openai", "https://generativelanguage.googleapis.com/v1beta/openai")]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/openai/", "https://generativelanguage.googleapis.com/v1beta/openai")]
    [InlineData("http://localhost:1234", "http://localhost:1234/v1")]
    [InlineData("http://localhost:1234/v1/", "http://localhost:1234/v1")]
    [InlineData("https://open.example.cn/api/paas/v4", "https://open.example.cn/api/paas/v4")]
    public void ApiRoot_FollowsTheDialect_GeminiGetsNoExtraV1Segment(string baseUrl, string expected)
        => Assert.Equal(expected, OpenAiDialects.ForBaseUrl(baseUrl).ResolveApiRoot(baseUrl));

    [Fact]
    public void Gemini_DropsEmptyPropertiesMaps_AtAnyDepth_AndKeepsEverythingElse()
    {
        var schema = new
        {
            type = "object",
            properties = new
            {
                path = new { type = "string", description = "Relative path" },
                options = new { type = "object", properties = new { } },
                items = new { type = "array", items = new { type = "object", properties = new { } } }
            },
            required = new[] { "path" }
        };

        var json = JsonSerializer.Serialize(OpenAiDialects.Gemini.SanitizeToolSchema(schema));

        Assert.Equal(
            "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\",\"description\":\"Relative path\"}," +
            "\"options\":{\"type\":\"object\"},\"items\":{\"type\":\"array\",\"items\":{\"type\":\"object\"}}},\"required\":[\"path\"]}",
            json);

        Assert.Equal(
            "{\"type\":\"object\"}",
            JsonSerializer.Serialize(OpenAiDialects.Gemini.SanitizeToolSchema(new { type = "object", properties = new { } })));
    }

    [Fact]
    public void Default_SendsTheSchemaUnchanged()
    {
        var schema = new { type = "object", properties = new { } };
        Assert.Same(schema, OpenAiDialects.Default.SanitizeToolSchema(schema));
    }

    [Theory]
    [InlineData("{\"error\":{\"message\":\"registry.ollama.ai/library/gemma:2b does not support tools\"}}", true)]
    [InlineData("{\"error\":\"Unrecognized request argument supplied: tools\"}", true)]
    [InlineData("{\"error\":{\"message\":\"Function calling is not supported for this model\"}}", true)]
    [InlineData("{\"error\":\"\\\"auto\\\" tool choice requires --enable-auto-tool-choice\"}", true)]
    [InlineData("[{\"error\":{\"code\":400,\"message\":\"Function call is missing a thought_signature in functionCall parts.\"}}]", false)]
    [InlineData("[{\"error\":{\"code\":400,\"message\":\"Request contains an invalid argument.\",\"status\":\"INVALID_ARGUMENT\"}}]", false)]
    [InlineData("{\"error\":\"max_tokens is too large\"}", false)]
    [InlineData("{\"error\":\"Unsupported parameter: stream_options\"}", false)]
    public void ToolsUnsupported_IsRecognisedOnlyWhenTheBodySaysSo(string body, bool expected)
        => Assert.Equal(expected, OpenAiFallbackRules.IsToolsUnsupported(body));
}
