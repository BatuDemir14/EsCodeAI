using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EsCode.Infrastructure.Llm;

public sealed class OpenAiCompatibleLlmClient : ILlmClient
{
    /// <summary>
    /// Longest wait for a chat request to start answering before it fails with a Network error, unless the
    /// request sets its own (<see cref="LlmCompletionRequest.FirstByteTimeout"/>, from the settings).
    /// </summary>
    public static readonly TimeSpan DefaultFirstByteTimeout = TimeSpan.FromSeconds(LlmTimeouts.DefaultFirstByteSeconds);

    private const int MaxLoggedBodyLength = 2000;

    private readonly HttpClient _httpClient;
    private readonly LlmHttpSender _sender;
    private readonly ILogger<OpenAiCompatibleLlmClient> _logger;

    public OpenAiCompatibleLlmClient(
        HttpClient httpClient,
        LlmRetryPolicy? retryPolicy = null,
        ILogger<OpenAiCompatibleLlmClient>? logger = null,
        TimeSpan? firstByteTimeout = null)
    {
        _httpClient = httpClient;
        _logger = logger ?? NullLogger<OpenAiCompatibleLlmClient>.Instance;
        _sender = new LlmHttpSender(httpClient, retryPolicy, firstByteTimeout ?? DefaultFirstByteTimeout, _logger);
    }

    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var dialect = OpenAiDialects.ForBaseUrl(request.Provider.BaseUrl);
        var endpoint = dialect.ResolveApiRoot(request.Provider.BaseUrl) + "/chat/completions";
        var attempt = new RequestShape(request, IncludeTools: true, IncludeStreamOptions: true);
        var fallbackUsed = false;
        var includeReasoning = request.Thinking != ThinkingLevel.Off;
        var reasoningDropped = false;
        var includeJson = request.JsonResponse && dialect.SupportsJsonResponseFormat;
        HttpResponseMessage? response = null;

        while (response is null)
        {
            LlmApiException? error = null;
            var shape = attempt;
            var withReasoning = includeReasoning;
            var withJson = includeJson;
            await foreach (var step in _sender.SendAsync(
                () => OpenAiRequestBuilder.Build(endpoint, shape.Request, shape.IncludeTools, shape.IncludeStreamOptions, dialect, withReasoning, withJson),
                new LlmCallContext(request.Provider.Id, dialect.NormalizeModelId(request.ModelId), request.FirstByteTimeout),
                ct))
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

            if (error.StatusCode != 400)
            {
                throw error;
            }

            // A 400 is never swallowed silently: the body says which part of the request was rejected.
            LogBadRequest(endpoint, dialect, request, shape, error);

            if (includeJson && OpenAiFallbackRules.IsResponseFormatRejection(error.ProviderMessage))
            {
                // The model or endpoint does not take a JSON response format: ask again without it (the prompt still asks for JSON).
                LogFallback("response_format rejected; retrying without it", endpoint, request.ModelId);
                includeJson = false;
                continue;
            }

            bool namesOtherFallback =
                OpenAiFallbackRules.IsStreamOptionsRejection(error.ProviderMessage) ||
                (request.Tools is { Count: > 0 } && OpenAiFallbackRules.IsToolsUnsupported(error.ProviderMessage));
            if (includeReasoning && error.Kind == LlmErrorKind.BadRequest && (fallbackUsed || !namesOtherFallback))
            {
                // Fallback 0: the model may not take `reasoning_effort`; retry once without it. If that request
                // fails as well, its own error surfaces, so an unrelated bad request is never hidden.
                LogFallback("request with reasoning_effort rejected; retrying without it", endpoint, request.ModelId);
                includeReasoning = false;
                reasoningDropped = true;
                continue;
            }

            if (fallbackUsed)
            {
                throw error;
            }

            fallbackUsed = true;
            if (OpenAiFallbackRules.IsStreamOptionsRejection(error.ProviderMessage))
            {
                // Fallback 1: a strict local/custom server rejects `stream_options`; retry without it.
                LogFallback("stream_options rejected; retrying without it", endpoint, request.ModelId);
                attempt = new RequestShape(request, IncludeTools: true, IncludeStreamOptions: false);
            }
            else if (request.Tools is { Count: > 0 } && OpenAiFallbackRules.IsToolsUnsupported(error.ProviderMessage))
            {
                // Fallback 2: the endpoint said it cannot do native tool calling; use the text protocol.
                LogFallback("native tool calling unsupported; falling back to the <tool_call> text protocol", endpoint, request.ModelId);
                yield return new LlmStreamChunk(Notice: LlmStreamNotice.TextToolProtocolFallback);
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

        if (reasoningDropped)
        {
            yield return new LlmStreamChunk(Notice: LlmStreamNotice.ThinkingUnsupported);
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

    private void LogBadRequest(
        string endpoint,
        IOpenAiDialect dialect,
        LlmCompletionRequest request,
        RequestShape shape,
        LlmApiException error)
    {
        if (!_logger.IsEnabled(LogLevel.Warning)) return;

        _logger.LogWarning(
            "LLM endpoint {Endpoint} ({Dialect} dialect, model {Model}) rejected the request with 400 (tools sent: {ToolsSent}, stream_options sent: {StreamOptionsSent}): {Body}",
            endpoint,
            dialect.Name,
            dialect.NormalizeModelId(request.ModelId),
            shape.IncludeTools && request.Tools is { Count: > 0 },
            shape.IncludeStreamOptions && dialect.SupportsStreamOptions,
            Truncate(error.ProviderMessage));
    }

    private void LogFallback(string reason, string endpoint, string modelId)
    {
        if (!_logger.IsEnabled(LogLevel.Warning)) return;
        _logger.LogWarning("LLM fallback for model {Model} at {Endpoint}: {Reason}", modelId, endpoint, reason);
    }

    private static string Truncate(string body)
    {
        var redacted = LlmFailureLog.Redact(body);
        return redacted.Length <= MaxLoggedBodyLength ? redacted : redacted[..MaxLoggedBodyLength] + "...";
    }

    public async Task<List<LlmModelInfo>> DiscoverModelsAsync(
        LlmProviderConfig provider,
        string apiKey,
        CancellationToken ct = default)
    {
        var dialect = OpenAiDialects.ForBaseUrl(provider.BaseUrl);
        var endpoint = dialect.ResolveApiRoot(provider.BaseUrl) + "/models";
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
                    var id = dialect.NormalizeModelId(idProp.GetString() ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(id) &&
                        !id.Contains("embed", StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(new LlmModelInfo
                        {
                            Id = id,
                            DisplayName = id,
                            ProviderId = provider.Id,
                            ContextWindow = KnownModelLimits.DefaultContextWindow,
                            MaxOutputTokens = KnownModelLimits.DefaultMaxOutputTokens,
                            SupportsTools = true,
                            SupportsStreaming = true
                        });
                        KnownModelLimits.ApplyTo(list[^1]);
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
                targetModel = OpenAiDialects.ForBaseUrl(provider.BaseUrl).NormalizeModelId(targetModel ?? string.Empty);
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
}
