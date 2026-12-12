using System.Diagnostics;
using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Llm;

public sealed class AnthropicLlmClient : ILlmClient
{
    private readonly HttpClient _httpClient;

    public AnthropicLlmClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public LlmProviderKind SupportedKind => LlmProviderKind.Anthropic;

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var baseUrl = (request.Provider.BaseUrl ?? "https://api.anthropic.com").Trim().TrimEnd('/');
        if (baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            baseUrl = baseUrl[..^3];
        }
        var endpoint = baseUrl + "/v1/messages";

        var systemPrompt = string.Join("\n\n", request.Messages.Where(m => m.Role == "system").Select(m => m.Content));
        var anthropicMessages = new List<object>();

        foreach (var m in request.Messages.Where(m => m.Role != "system"))
        {
            if (m.Role == "assistant" && m.ToolCalls is { Count: > 0 })
            {
                var blocks = new List<object>();
                if (!string.IsNullOrWhiteSpace(m.Content))
                {
                    blocks.Add(new { type = "text", text = m.Content });
                }
                foreach (var tc in m.ToolCalls)
                {
                    object parsedInput;
                    try
                    {
                        parsedInput = JsonSerializer.Deserialize<JsonElement>(tc.ArgumentsJson);
                    }
                    catch
                    {
                        parsedInput = new { };
                    }
                    blocks.Add(new { type = "tool_use", id = tc.Id, name = tc.Name, input = parsedInput });
                }
                anthropicMessages.Add(new { role = "assistant", content = blocks });
            }
            else if (m.Role == "tool")
            {
                anthropicMessages.Add(new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "tool_result", tool_use_id = m.ToolCallId ?? string.Empty, content = m.Content }
                    }
                });
            }
            else
            {
                anthropicMessages.Add(new { role = m.Role == "assistant" ? "assistant" : "user", content = m.Content });
            }
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.ModelId,
            ["max_tokens"] = request.MaxTokens,
            ["temperature"] = request.Temperature,
            ["system"] = systemPrompt,
            ["messages"] = anthropicMessages,
            ["stream"] = true
        };

        if (request.Tools is { Count: > 0 })
        {
            payload["tools"] = request.Tools.Select(t => new
            {
                name = t.Name,
                description = t.Description,
                input_schema = t.ParametersSchema
            }).ToArray();
        }

        using var httpReq = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        httpReq.Headers.Add("x-api-key", request.ApiKeyPlaintext);
        httpReq.Headers.Add("anthropic-version", "2023-06-01");

        using var resp = await _httpClient.SendAsync(httpReq, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Anthropic API Error ({(int)resp.StatusCode}): {err}");
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        string? currentToolId = null;
        string? currentToolName = null;
        var currentToolArgs = new StringBuilder();
        int? inputTokens = null;
        int? outputTokens = null;

        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null) break;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line["data:".Length..].Trim();
            if (string.IsNullOrWhiteSpace(data)) continue;

            JsonDocument? doc = null;
            try { doc = JsonDocument.Parse(data); } catch { continue; }

            using (doc)
            {
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var tp) ? tp.GetString() : null;
                if (type == "message_start" &&
                    root.TryGetProperty("message", out var msgObj) &&
                    msgObj.TryGetProperty("usage", out var startUsage))
                {
                    if (startUsage.TryGetProperty("input_tokens", out var it) && it.TryGetInt32(out var itv))
                        inputTokens = itv;
                    if (startUsage.TryGetProperty("output_tokens", out var ot) && ot.TryGetInt32(out var otv))
                        outputTokens = otv;
                }
                else if (type == "message_delta" && root.TryGetProperty("usage", out var deltaUsage))
                {
                    if (deltaUsage.TryGetProperty("output_tokens", out var ot) && ot.TryGetInt32(out var otv))
                        outputTokens = otv;
                }
                else if (type == "content_block_start" &&
                    root.TryGetProperty("content_block", out var cb) &&
                    cb.TryGetProperty("type", out var cbt) &&
                    cbt.GetString() == "tool_use")
                {
                    currentToolId = cb.GetProperty("id").GetString();
                    currentToolName = cb.GetProperty("name").GetString();
                    currentToolArgs.Clear();
                }
                else if (type == "content_block_delta" && root.TryGetProperty("delta", out var delta))
                {
                    var dtype = delta.TryGetProperty("type", out var dtp) ? dtp.GetString() : null;
                    if (dtype == "text_delta" && delta.TryGetProperty("text", out var txt))
                    {
                        yield return new LlmStreamChunk(ContentDelta: txt.GetString());
                    }
                    else if (dtype == "thinking_delta" && delta.TryGetProperty("thinking", out var thk))
                    {
                        yield return new LlmStreamChunk(ReasoningDelta: thk.GetString());
                    }
                    else if (dtype == "input_json_delta" && delta.TryGetProperty("partial_json", out var pj))
                    {
                        currentToolArgs.Append(pj.GetString());
                    }
                }
                else if (type == "content_block_stop" && !string.IsNullOrWhiteSpace(currentToolName))
                {
                    var argsJson = currentToolArgs.Length == 0 ? "{}" : currentToolArgs.ToString();
                    yield return new LlmStreamChunk(CompletedToolCall: new LlmToolCall(
                        currentToolId ?? Guid.NewGuid().ToString("N")[..12],
                        currentToolName!,
                        argsJson));
                    currentToolId = null;
                    currentToolName = null;
                    currentToolArgs.Clear();
                }
            }
        }

        if (inputTokens.HasValue || outputTokens.HasValue)
        {
            yield return new LlmStreamChunk(PromptTokens: inputTokens, CompletionTokens: outputTokens);
        }
    }

    public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default)
    {
        return Task.FromResult(new List<LlmModelInfo>
        {
            new() { Id = "claude-sonnet-4-5", DisplayName = "Claude Sonnet 4.5", ProviderId = provider.Id, ContextWindow = 200000, MaxOutputTokens = 8192 },
            new() { Id = "claude-opus-4-5", DisplayName = "Claude Opus 4.5", ProviderId = provider.Id, ContextWindow = 200000, MaxOutputTokens = 8192 },
            new() { Id = "claude-3-5-haiku-latest", DisplayName = "Claude 3.5 Haiku", ProviderId = provider.Id, ContextWindow = 200000, MaxOutputTokens = 8192 }
        });
    }

    public async Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(
        LlmProviderConfig provider,
        string apiKey,
        string? modelId,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, "Anthropic API key is required.", 0);
        }

        try
        {
            var req = new LlmCompletionRequest(
                provider,
                apiKey,
                !string.IsNullOrWhiteSpace(modelId) ? modelId! : provider.DefaultModel,
                new List<LlmChatMessage> { new("user", "Ping") },
                null,
                0.0,
                16);

            await foreach (var _ in StreamChatAsync(req, ct))
            {
                break;
            }
            sw.Stop();
            return (true, "Connected to Anthropic Claude API.", sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return (false, $"Anthropic test failed: {ex.Message}", sw.ElapsedMilliseconds);
        }
    }
}

public sealed class LlmClientFactory : ILlmClientFactory
{
    private readonly IEnumerable<ILlmClient> _clients;

    public LlmClientFactory(IEnumerable<ILlmClient> clients)
    {
        _clients = clients;
    }

    public ILlmClient CreateClient(LlmProviderKind kind)
    {
        return _clients.FirstOrDefault(c => c.SupportedKind == kind)
               ?? throw new NotSupportedException($"No ILlmClient registered for provider kind '{kind}'.");
    }
}
