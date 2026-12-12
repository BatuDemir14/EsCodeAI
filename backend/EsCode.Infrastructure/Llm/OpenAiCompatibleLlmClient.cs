using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Llm;

public sealed class OpenAiCompatibleLlmClient : ILlmClient
{
    private readonly HttpClient _httpClient;

    public OpenAiCompatibleLlmClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    private sealed class ToolCallAccumulator
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public StringBuilder Arguments { get; } = new();
    }

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var endpoint = NormalizeBaseUrl(request.Provider.BaseUrl) + "/chat/completions";
        var response = await SendCompletionHttpRequestAsync(endpoint, request, includeTools: true, includeStreamOptions: true, ct);

        // Fallback 1: If a strict local/custom server rejects `stream_options`, retry without `stream_options`
        if (!response.IsSuccessStatusCode && (int)response.StatusCode == 400)
        {
            var firstErr = await response.Content.ReadAsStringAsync(ct);
            response.Dispose();

            if (firstErr.Contains("stream_options", StringComparison.OrdinalIgnoreCase))
            {
                response = await SendCompletionHttpRequestAsync(endpoint, request, includeTools: true, includeStreamOptions: false, ct);
            }
            else if (request.Tools is { Count: > 0 })
            {
                // Fallback 2: Model/endpoint does not support native OpenAI `tools`
                var fallbackMessages = InjectXmlToolInstructions(request.Messages, request.Tools);
                var fallbackReq = request with { Messages = fallbackMessages, Tools = null };
                response = await SendCompletionHttpRequestAsync(endpoint, fallbackReq, includeTools: false, includeStreamOptions: false, ct);
            }
            else
            {
                throw new HttpRequestException($"LLM API Error (400): {firstErr}");
            }
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var errBody = await response.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException($"LLM API Error ({(int)response.StatusCode}): {errBody}");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            var toolAccumulators = new SortedDictionary<int, ToolCallAccumulator>();
            int? promptTokens = null;
            int? completionTokens = null;

            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal))
                {
                    continue;
                }

                var data = line["data:".Length..].Trim();
                if (data == "[DONE]")
                {
                    break;
                }

                JsonDocument? doc = null;
                try
                {
                    doc = JsonDocument.Parse(data);
                }
                catch
                {
                    continue;
                }

                using (doc)
                {
                    var root = doc.RootElement;
                    if (root.TryGetProperty("usage", out var usageElem) && usageElem.ValueKind == JsonValueKind.Object)
                    {
                        if (usageElem.TryGetProperty("prompt_tokens", out var pt) && pt.TryGetInt32(out var ptv))
                            promptTokens = ptv;
                        if (usageElem.TryGetProperty("completion_tokens", out var cpt) && cpt.TryGetInt32(out var cptv))
                            completionTokens = cptv;
                    }

                    if (!root.TryGetProperty("choices", out var choices) ||
                        choices.ValueKind != JsonValueKind.Array ||
                        choices.GetArrayLength() == 0)
                    {
                        continue;
                    }

                    var choice = choices[0];
                    if (choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
                    {
                        if (delta.TryGetProperty("reasoning_content", out var rc) && rc.ValueKind == JsonValueKind.String)
                        {
                            var rText = rc.GetString();
                            if (!string.IsNullOrEmpty(rText))
                            {
                                yield return new LlmStreamChunk(ReasoningDelta: rText);
                            }
                        }

                        if (delta.TryGetProperty("content", out var cc) && cc.ValueKind == JsonValueKind.String)
                        {
                            var cText = cc.GetString();
                            if (!string.IsNullOrEmpty(cText))
                            {
                                yield return new LlmStreamChunk(ContentDelta: cText);
                            }
                        }

                        if (delta.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var tc in tcs.EnumerateArray())
                            {
                                int idx = tc.TryGetProperty("index", out var idxProp) && idxProp.TryGetInt32(out var iv) ? iv : 0;
                                if (!toolAccumulators.TryGetValue(idx, out var acc))
                                {
                                    acc = new ToolCallAccumulator();
                                    toolAccumulators[idx] = acc;
                                }

                                if (tc.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                                {
                                    var idStr = idProp.GetString();
                                    if (!string.IsNullOrEmpty(idStr)) acc.Id = idStr;
                                }

                                if (tc.TryGetProperty("function", out var fnProp) && fnProp.ValueKind == JsonValueKind.Object)
                                {
                                    if (fnProp.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                                    {
                                        var nStr = nameProp.GetString();
                                        if (!string.IsNullOrEmpty(nStr)) acc.Name += nStr;
                                    }
                                    if (fnProp.TryGetProperty("arguments", out var argProp) && argProp.ValueKind == JsonValueKind.String)
                                    {
                                        var aStr = argProp.GetString();
                                        if (!string.IsNullOrEmpty(aStr)) acc.Arguments.Append(aStr);
                                    }
                                }
                            }
                        }
                    }
                    else if (choice.TryGetProperty("message", out var fullMsg) && fullMsg.ValueKind == JsonValueKind.Object)
                    {
                        // Handle non-streaming fallback responses transparently
                        if (fullMsg.TryGetProperty("reasoning_content", out var rc) && rc.ValueKind == JsonValueKind.String)
                        {
                            var rText = rc.GetString();
                            if (!string.IsNullOrEmpty(rText)) yield return new LlmStreamChunk(ReasoningDelta: rText);
                        }
                        if (fullMsg.TryGetProperty("content", out var cc) && cc.ValueKind == JsonValueKind.String)
                        {
                            var cText = cc.GetString();
                            if (!string.IsNullOrEmpty(cText)) yield return new LlmStreamChunk(ContentDelta: cText);
                        }
                        if (fullMsg.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array)
                        {
                            int idx = 0;
                            foreach (var tc in tcs.EnumerateArray())
                            {
                                var id = tc.TryGetProperty("id", out var idp) ? idp.GetString() ?? Guid.NewGuid().ToString("N")[..10] : Guid.NewGuid().ToString("N")[..10];
                                var fn = tc.GetProperty("function");
                                var name = fn.GetProperty("name").GetString() ?? string.Empty;
                                var args = fn.TryGetProperty("arguments", out var ap) ? ap.GetString() ?? "{}" : "{}";
                                toolAccumulators[idx++] = new ToolCallAccumulator { Id = id, Name = name }.AlsoAppend(args);
                            }
                        }
                    }
                }
            }

            foreach (var acc in toolAccumulators.Values)
            {
                if (!string.IsNullOrWhiteSpace(acc.Name))
                {
                    var callId = string.IsNullOrWhiteSpace(acc.Id) ? Guid.NewGuid().ToString("N")[..12] : acc.Id;
                    var argsJson = acc.Arguments.Length == 0 ? "{}" : acc.Arguments.ToString();
                    yield return new LlmStreamChunk(CompletedToolCall: new LlmToolCall(callId, acc.Name, argsJson));
                }
            }

            if (promptTokens.HasValue || completionTokens.HasValue)
            {
                yield return new LlmStreamChunk(PromptTokens: promptTokens, CompletionTokens: completionTokens);
            }
        }
    }

    private async Task<HttpResponseMessage> SendCompletionHttpRequestAsync(
        string endpoint,
        LlmCompletionRequest request,
        bool includeTools,
        bool includeStreamOptions,
        CancellationToken ct)
    {
        var messagesPayload = new List<object>();
        foreach (var m in request.Messages)
        {
            if (m.Role == "assistant" && m.ToolCalls is { Count: > 0 } && includeTools)
            {
                messagesPayload.Add(new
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
                messagesPayload.Add(new
                {
                    role = "tool",
                    tool_call_id = m.ToolCallId ?? string.Empty,
                    content = m.Content
                });
            }
            else if (m.Role == "tool" && !includeTools)
            {
                messagesPayload.Add(new
                {
                    role = "user",
                    content = $"[Tool Result for {m.Name}]:\n{m.Content}"
                });
            }
            else
            {
                messagesPayload.Add(new
                {
                    role = m.Role,
                    content = m.Content
                });
            }
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.ModelId,
            ["messages"] = messagesPayload,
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

        return await _httpClient.SendAsync(httpReq, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    public async Task<List<LlmModelInfo>> DiscoverModelsAsync(
        LlmProviderConfig provider,
        string apiKey,
        CancellationToken ct = default)
    {
        var endpoint = NormalizeBaseUrl(provider.BaseUrl) + "/models";
        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        using var resp = await _httpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadAsStringAsync(ct);

        using var doc = JsonDocument.Parse(body);
        var list = new List<LlmModelInfo>();
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("id", out var idProp))
                {
                    var id = idProp.GetString() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(id) &&
                        !id.Contains("embed", StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(new LlmModelInfo
                        {
                            Id = id,
                            DisplayName = id,
                            ProviderId = provider.Id,
                            ContextWindow = 32768,
                            MaxOutputTokens = 4096,
                            SupportsTools = true,
                            SupportsStreaming = true
                        });
                    }
                }
            }
        }
        return list;
    }

    public async Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(
        LlmProviderConfig provider,
        string apiKey,
        string? modelId,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var models = await DiscoverModelsAsync(provider, apiKey, ct);
            sw.Stop();
            var targetModel = !string.IsNullOrWhiteSpace(modelId) ? modelId : provider.DefaultModel;
            if (models.Count > 0)
            {
                var found = models.Any(m => string.Equals(m.Id, targetModel, StringComparison.OrdinalIgnoreCase));
                var msg = found
                    ? $"Connected ({models.Count} model(s) online, '{targetModel}' ready)"
                    : $"Connected ({models.Count} model(s) online: {string.Join(", ", models.Take(3).Select(m => m.Id))})";
                return (true, msg, sw.ElapsedMilliseconds);
            }
            return (true, "Endpoint reachable (0 chat models currently loaded).", sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return (false, $"Connection failed: {ex.Message}", sw.ElapsedMilliseconds);
        }
    }

    private static List<LlmChatMessage> InjectXmlToolInstructions(
        List<LlmChatMessage> original,
        List<LlmToolDefinition> tools)
    {
        var toolDoc = new StringBuilder();
        toolDoc.AppendLine("\n\n## Tool Calling Format");
        toolDoc.AppendLine("When you need to call a tool, emit an XML block in this exact format:");
        toolDoc.AppendLine("<tool_call>{\"name\": \"tool_name\", \"arguments\": {\"param\": \"value\"}}</tool_call>");
        toolDoc.AppendLine("Available tools:");
        foreach (var t in tools)
        {
            toolDoc.AppendLine($"- {t.Name}: {t.Description} | Schema: {JsonSerializer.Serialize(t.ParametersSchema)}");
        }

        var copy = new List<LlmChatMessage>(original.Count);
        for (int i = 0; i < original.Count; i++)
        {
            if (i == 0 && original[i].Role == "system")
            {
                copy.Add(original[i] with { Content = original[i].Content + toolDoc });
            }
            else
            {
                copy.Add(original[i]);
            }
        }
        return copy;
    }

    private static string NormalizeBaseUrl(string url)
    {
        var trimmed = (url ?? string.Empty).Trim().TrimEnd('/');
        if (!trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.Contains("/v1/", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.Contains("/api/", StringComparison.OrdinalIgnoreCase))
        {
            trimmed += "/v1";
        }
        return trimmed;
    }
}

internal static class AccExtensions
{
    public static T AlsoAppend<T>(this T acc, string args) where T : class
    {
        var prop = typeof(T).GetProperty("Arguments");
        if (prop?.GetValue(acc) is StringBuilder sb) sb.Append(args);
        return acc;
    }
}
