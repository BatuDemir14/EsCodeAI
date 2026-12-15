using System.Diagnostics;
using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace EsCode.Infrastructure.Llm;

public sealed class AnthropicLlmClient : ILlmClient
{
    private readonly LlmHttpSender _sender;

    public AnthropicLlmClient(
        HttpClient httpClient,
        LlmRetryPolicy? retryPolicy = null,
        ILogger<AnthropicLlmClient>? logger = null)
    {
        _sender = new LlmHttpSender(httpClient, retryPolicy, logger: logger);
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

        // First attempt carries the thinking parameters; a 400 answer gets one retry without them.
        bool includeThinking = request.Thinking != ThinkingLevel.Off;
        bool thinkingDropped = false;
        HttpResponseMessage? response = null;

        while (response is null)
        {
            var body = AnthropicRequestBuilder.BuildBody(request, includeThinking);
            HttpRequestMessage CreateRequest()
            {
                var httpReq = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
                httpReq.Headers.Add("x-api-key", request.ApiKeyPlaintext);
                httpReq.Headers.Add("anthropic-version", "2023-06-01");
                return httpReq;
            }

            LlmApiException? error = null;
            await foreach (var step in _sender.SendAsync(CreateRequest, new LlmCallContext(request.Provider.Id, request.ModelId, request.FirstByteTimeout), ct))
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

            // Only a plain 400 can mean "this model does not take the thinking parameter". If the retry fails
            // too, its own error surfaces, so an unrelated bad request is never hidden.
            if (!includeThinking || error.StatusCode != 400 || error.Kind != LlmErrorKind.BadRequest)
            {
                throw error;
            }

            includeThinking = false;
            thinkingDropped = true;
        }

        if (thinkingDropped)
        {
            yield return new LlmStreamChunk(Notice: LlmStreamNotice.ThinkingUnsupported);
        }

        using var resp = response;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var parser = new AnthropicStreamParser();

        while (!ct.IsCancellationRequested)
        {
            var line = await LlmHttpSender.ReadLineAsync(reader, ct);
            if (line is null) break;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line["data:".Length..].Trim();
            if (string.IsNullOrWhiteSpace(data)) continue;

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
