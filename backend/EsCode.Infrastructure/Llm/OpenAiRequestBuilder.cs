using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Llm;

/// <summary>Builds the <c>/chat/completions</c> request of an OpenAI-compatible endpoint.</summary>
internal static class OpenAiRequestBuilder
{
    public static HttpRequestMessage Build(
        string endpoint,
        LlmCompletionRequest request,
        bool includeTools,
        bool includeStreamOptions)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.ModelId,
            ["messages"] = BuildMessages(request.Messages, includeTools),
            ["temperature"] = request.Temperature,
            ["max_tokens"] = request.MaxTokens,
            ["stream"] = true
        };

        if (includeStreamOptions)
        {
            payload["stream_options"] = new { include_usage = true };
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
                    parameters = t.ParametersSchema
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
                    content = string.IsNullOrEmpty(m.Content) ? null : m.Content,
                    tool_calls = m.ToolCalls.Select(tc => new
                    {
                        id = tc.Id,
                        type = "function",
                        function = new { name = tc.Name, arguments = tc.ArgumentsJson }
                    }).ToArray()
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
}
