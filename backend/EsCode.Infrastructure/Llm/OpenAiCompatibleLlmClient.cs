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
    private readonly LlmHttpSender _sender;

    public OpenAiCompatibleLlmClient(HttpClient httpClient, LlmRetryPolicy? retryPolicy = null)
    {
        _httpClient = httpClient;
        _sender = new LlmHttpSender(httpClient, retryPolicy);
    }

    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var endpoint = NormalizeBaseUrl(request.Provider.BaseUrl) + "/chat/completions";
        var attempt = new RequestShape(request, IncludeTools: true, IncludeStreamOptions: true);
        var fallbackUsed = false;
        HttpResponseMessage? response = null;

        while (response is null)
        {
            LlmApiException? error = null;
            var shape = attempt;
            await foreach (var step in _sender.SendAsync(
                () => OpenAiRequestBuilder.Build(endpoint, shape.Request, shape.IncludeTools, shape.IncludeStreamOptions), ct))
            {
                if (step.Retry is not null)
                {
                    yield return new LlmStreamChunk(Retry: step.Retry);
                }
                response = step.Response ?? response;
                error = step.Error ?? error;
            }

            if (response is not null) break;
            if (error is null) throw new InvalidOperationException("LLM request finished without a response or an error.");

            if (error.StatusCode != 400 || fallbackUsed)
            {
                throw error;
            }

            fallbackUsed = true;
            if (error.ProviderMessage.Contains("stream_options", StringComparison.OrdinalIgnoreCase))
            {
                // Fallback 1: a strict local/custom server rejects `stream_options`; retry without it.
                attempt = new RequestShape(request, IncludeTools: true, IncludeStreamOptions: false);
            }
            else if (request.Tools is { Count: > 0 })
            {
                // Fallback 2: model/endpoint does not support native OpenAI `tools`; use the text protocol.
                var fallbackMessages = XmlToolProtocol.InjectInstructions(request.Messages, request.Tools);
                attempt = new RequestShape(
                    request with { Messages = fallbackMessages, Tools = null },
                    IncludeTools: false,
                    IncludeStreamOptions: false);
            }
            else
            {
                throw error;
            }
        }

        using (response)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var parser = new OpenAiStreamParser();

            while (!ct.IsCancellationRequested)
            {
                var line = await LlmHttpSender.ReadLineAsync(reader, ct);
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

                foreach (var chunk in parser.ParseData(data))
                {
                    yield return chunk;
                }
            }

            foreach (var chunk in parser.Complete())
            {
                yield return chunk;
            }
        }
    }

    private sealed record RequestShape(LlmCompletionRequest Request, bool IncludeTools, bool IncludeStreamOptions);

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
