using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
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

/// <summary>
/// Client for the LCW GPT corporate gateway: <c>POST /api/service/message</c> (Bearer key) answering with the
/// Vercel AI SDK data stream, and <c>GET /api/service/models</c>. The gateway has no native tool API, so tools
/// always run on the &lt;tool_call&gt; text protocol (<see cref="XmlToolProtocol"/>). The key goes only to the
/// configured base URL and is masked in every error this client raises.
/// </summary>
public sealed class LcwGptLlmClient : ILlmClient
{
    /// <summary>Shown when the gateway answers with an HTML page (landing page or wrong base URL) instead of JSON.</summary>
    public const string HtmlInsteadOfJsonMessage =
        "LCW GPT JSON yerine bir HTML sayfası döndürdü. Taban adresi yalnızca sunucu adresi olmalı " +
        "(ör. https://lcwgpt-test.lcwaikiki.com, sonunda /v1 veya başka yol olmadan).";

    private readonly HttpClient _httpClient;
    private readonly LlmHttpSender _sender;
    private readonly int _maxPromptChars;

    public LcwGptLlmClient(
        HttpClient httpClient,
        LlmRetryPolicy? retryPolicy = null,
        ILogger<LcwGptLlmClient>? logger = null,
        TimeSpan? firstByteTimeout = null,
        int maxPromptChars = LcwGptPromptLayout.DefaultMaxPromptChars)
    {
        _maxPromptChars = Math.Max(1_000, maxPromptChars);
        _httpClient = httpClient;
        _sender = new LlmHttpSender(
            httpClient,
            retryPolicy,
            firstByteTimeout ?? OpenAiCompatibleLlmClient.DefaultFirstByteTimeout,
            logger ?? (ILogger)NullLogger<LcwGptLlmClient>.Instance);
    }

    public LlmProviderKind SupportedKind => LlmProviderKind.LcwGpt;

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var endpoint = LcwGptRequestBuilder.ResolveApiRoot(request.Provider.BaseUrl) + LcwGptRequestBuilder.MessagePath;
        var effective = request;
        if (request.Tools is { Count: > 0 } tools)
        {
            // No native tool calling at this gateway: describe the tools in the system prompt instead.
            yield return new LlmStreamChunk(Notice: LlmStreamNotice.TextToolProtocolFallback);
            var messages = request.Messages;
            if (messages.Count == 0 || messages[0].Role != "system")
            {
                messages = [new LlmChatMessage("system", string.Empty), .. messages];
            }
            effective = request with { Messages = XmlToolProtocol.InjectInstructions(messages, tools), Tools = null };
        }

        var body = LcwGptRequestBuilder.BuildBody(effective, LcwGptPromptLayout.NewNonce(), _maxPromptChars);
        HttpResponseMessage? response = null;
        LlmApiException? error = null;
        await foreach (var step in _sender.SendAsync(
            () => LcwGptRequestBuilder.Build(endpoint, body, request.ApiKeyPlaintext),
            new LlmCallContext(request.Provider.Id, request.ModelId, request.FirstByteTimeout),
            ct))
        {
            if (step.Retry is not null)
            {
                yield return new LlmStreamChunk(Retry: step.Retry);
            }
            response = step.Response ?? response;
            error = step.Error ?? error;
        }

        if (response is null)
        {
            if (error is null) throw new InvalidOperationException("LLM request finished without a response or an error.");
            throw Scrub(error, request.ApiKeyPlaintext);
        }

        using (response)
        {
            var parser = new LcwGptStreamParser();
            if (IsJson(response.Content.Headers.ContentType))
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                List<LlmStreamChunk> parsed;
                try
                {
                    parsed = parser.ParseNonStreamingBody(text);
                }
                catch (LlmApiException ex)
                {
                    throw Scrub(ex, request.ApiKeyPlaintext);
                }
                foreach (var chunk in parsed)
                {
                    yield return chunk;
                }
            }
            else
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (!ct.IsCancellationRequested)
                {
                    var line = await LlmHttpSender.ReadLineAsync(reader, ct);
                    if (line is null) break;

                    List<LlmStreamChunk> parsed;
                    try
                    {
                        parsed = parser.ParseLine(line);
                    }
                    catch (LlmApiException ex)
                    {
                        throw Scrub(ex, request.ApiKeyPlaintext);
                    }
                    foreach (var chunk in parsed)
                    {
                        yield return chunk;
                    }
                }
            }

            ct.ThrowIfCancellationRequested();
            foreach (var chunk in parser.Complete())
            {
                yield return chunk;
            }
        }
    }

    public async Task<List<LlmModelInfo>> DiscoverModelsAsync(
        LlmProviderConfig provider,
        string apiKey,
        CancellationToken ct = default)
    {
        var endpoint = LcwGptRequestBuilder.ResolveApiRoot(provider.BaseUrl) + LcwGptRequestBuilder.ModelsPath;
        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        using var resp = await _httpClient.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            var failure = LlmErrorClassifier.FromResponse(
                (int)resp.StatusCode,
                LooksLikeHtml(body) ? HtmlInsteadOfJsonMessage : LlmFailureLog.Sanitize(body));
            throw Scrub(failure, apiKey);
        }
        if (LooksLikeHtml(body))
        {
            throw new InvalidOperationException(HtmlInsteadOfJsonMessage);
        }

        List<string> ids;
        try
        {
            ids = LcwGptModelList.Parse(body);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException(
                "LCW GPT model listesi okunamadı (beklenmeyen yanıt): " + Redact(LlmFailureLog.Sanitize(body), apiKey));
        }

        var list = new List<LlmModelInfo>(ids.Count);
        foreach (var id in ids)
        {
            var model = new LlmModelInfo
            {
                Id = id,
                DisplayName = id,
                ProviderId = provider.Id,
                ContextWindow = KnownModelLimits.DefaultContextWindow,
                MaxOutputTokens = KnownModelLimits.DefaultMaxOutputTokens,
                SupportsTools = true,
                SupportsStreaming = true
            };
            KnownModelLimits.ApplyTo(model);
            list.Add(model);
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
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, "LCW GPT API anahtarı gerekli (sk_...).", 0);
        }

        try
        {
            var models = await DiscoverModelsAsync(provider, apiKey, ct);
            sw.Stop();
            var target = !string.IsNullOrWhiteSpace(modelId) ? modelId : provider.DefaultModel;
            if (models.Count == 0)
            {
                return (true, "LCW GPT'ye bağlanıldı (model listesi boş).", sw.ElapsedMilliseconds);
            }
            var found = models.Any(m => string.Equals(m.Id, target, StringComparison.OrdinalIgnoreCase));
            var msg = found
                ? $"LCW GPT'ye bağlanıldı ({models.Count} model, '{target}' hazır)"
                : $"LCW GPT'ye bağlanıldı ({models.Count} model: {string.Join(", ", models.Take(3).Select(m => m.Id))})";
            return (true, msg, sw.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            sw.Stop();
            return (false, $"LCW GPT bağlantısı başarısız: {Redact(ex.Message, apiKey)}", sw.ElapsedMilliseconds);
        }
    }

    private static bool IsJson(MediaTypeHeaderValue? contentType) =>
        contentType?.MediaType is { } media &&
        (media.Equals("application/json", StringComparison.OrdinalIgnoreCase) ||
         media.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    private static bool LooksLikeHtml(string body) => body.TrimStart().StartsWith('<');

    /// <summary>Masks the exact key (any format) and key-shaped tokens in a message.</summary>
    private static string Redact(string? message, string? apiKey)
    {
        var text = message ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(apiKey) && apiKey.Length >= 4)
        {
            text = text.Replace(apiKey, "[redacted]", StringComparison.Ordinal);
        }
        return LlmFailureLog.Redact(text);
    }

    private static LlmApiException Scrub(LlmApiException error, string? apiKey)
    {
        var clean = Redact(error.ProviderMessage, apiKey);
        return clean == error.ProviderMessage
            ? error
            : new LlmApiException(error.Kind, error.StatusCode, clean, error.RetryAfter, error.Attempts, error.InnerException, error.IsRetryable);
    }
}
