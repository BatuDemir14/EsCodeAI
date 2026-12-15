using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Llm;

/// <summary>Builds the <c>/chat/completions</c> request of an OpenAI-compatible endpoint.</summary>
internal static class OpenAiRequestBuilder
{
    public static HttpRequestMessage Build(
        string endpoint,
        LlmCompletionRequest request,
        bool includeTools,
        bool includeStreamOptions,
        IOpenAiDialect dialect,
        bool includeReasoning = true,
        bool includeResponseFormat = true)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = dialect.NormalizeModelId(request.ModelId),
            ["messages"] = BuildMessages(request.Messages, includeTools),
            ["temperature"] = request.Temperature,
            ["max_tokens"] = request.MaxTokens,
            ["stream"] = true
        };

        if (includeStreamOptions && dialect.SupportsStreamOptions)
        {
            payload["stream_options"] = new { include_usage = true };
        }

        // OpenAI chat completions `reasoning_effort` ("low" | "medium" | "high"); Gemini's OpenAI-compatible
        // endpoint maps the same values to its thinking levels. Off sends nothing: the model's default applies.
        if (includeReasoning && ThinkingLevels.EffortName(request.Thinking) is { } effort)
        {
            payload["reasoning_effort"] = effort;
        }

        if (includeResponseFormat && request.JsonResponse && dialect.SupportsJsonResponseFormat)
        {
            payload["response_format"] = new { type = "json_object" };
        }

        if (includeTools && request.Tools is { Count: > 0 })
        {
            payload["tools"] = request.Tools.Select(t => new
            {
                type = "function",
                function = new
                {
                    name = t.Name,
                    description = t.Description,
                    parameters = dialect.SanitizeToolSchema(t.ParametersSchema)
                }
            }).ToArray();
        }

        var httpReq = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(request.ApiKeyPlaintext))
        {
            httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.ApiKeyPlaintext);
        }

        return httpReq;
    }

    private static List<object> BuildMessages(List<LlmChatMessage> messages, bool includeTools)
    {
        var payload = new List<object>();
        foreach (var m in messages)
        {
            if (m.Role == "assistant" && m.ToolCalls is { Count: > 0 } && includeTools)
            {
                payload.Add(new
                {
                    role = "assistant",
                    content = string.IsNullOrWhiteSpace(m.Content) ? null : m.Content,
                    tool_calls = m.ToolCalls.Select(BuildToolCall).ToArray()
                });
            }
            else if (m.Role == "tool" && includeTools)
            {
                payload.Add(new
                {
                    role = "tool",
                    tool_call_id = m.ToolCallId ?? string.Empty,
                    content = m.Content
                });
            }
            else if (m.Role == "tool" && !includeTools)
            {
                payload.Add(new
                {
                    role = "user",
                    content = $"[Tool Result for {m.Name}]:\n{m.Content}"
                });
            }
            else
            {
                payload.Add(new
                {
                    role = m.Role,
                    content = m.Content
                });
            }
        }
        return payload;
    }

    /// <summary>
    /// Provider data that arrived with the call (<c>extra_content</c>, e.g. Gemini's thought signature) is echoed
    /// back unchanged: Gemini 3+ rejects a follow-up request whose function call lost its signature.
    /// </summary>
    private static Dictionary<string, object?> BuildToolCall(LlmToolCall call)
    {
        var payload = new Dictionary<string, object?>
        {
            ["id"] = call.Id,
            ["type"] = "function",
            ["function"] = new { name = call.Name, arguments = call.ArgumentsJson }
        };

        if (!string.IsNullOrWhiteSpace(call.ProviderExtraJson))
        {
            try
            {
                payload["extra_content"] = JsonNode.Parse(call.ProviderExtraJson);
            }
            catch (JsonException)
            {
                // Not valid JSON: nothing meaningful to echo.
            }
        }

        return payload;
    }
}
