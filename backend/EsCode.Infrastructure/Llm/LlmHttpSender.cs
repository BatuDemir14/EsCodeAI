using System.Runtime.CompilerServices;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Llm;

/// <summary>
/// Sends a streaming completion request and retries transient failures according to <see cref="LlmRetryPolicy"/>.
/// Retries happen only here, before any response content was read; a stream that breaks later is never replayed.
/// </summary>
internal sealed class LlmHttpSender
{
    private readonly HttpClient _httpClient;
    private readonly LlmRetryPolicy _policy;

    public LlmHttpSender(HttpClient httpClient, LlmRetryPolicy? policy)
    {
        _httpClient = httpClient;
        _policy = policy ?? new LlmRetryPolicy();
    }

    /// <param name="createRequest">Builds a fresh request per attempt (a request message cannot be sent twice).</param>
    public async IAsyncEnumerable<LlmSendStep> SendAsync(
        Func<HttpRequestMessage> createRequest,
        [EnumeratorCancellation] CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var (response, error) = await TrySendOnceAsync(createRequest, ct);
            if (response is not null)
            {
                yield return new LlmSendStep(Response: response);
                yield break;
            }

            if (!error!.IsRetryable || attempt >= _policy.MaxAttempts)
            {
                yield return new LlmSendStep(Error: error.WithAttempts(attempt));
                yield break;
            }

            var delay = LlmRetryPolicy.DelayFor(attempt, error.RetryAfter);
            yield return new LlmSendStep(Retry: new LlmRetryNotice(attempt + 1, _policy.MaxAttempts, delay.TotalSeconds, error.Kind));
            await _policy.WaitAsync(delay, ct);
        }
    }

    /// <summary>Reads one line of a response stream; a connection that breaks mid-stream becomes a Network error.</summary>
    public static async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken ct)
    {
        try
        {
            return await reader.ReadLineAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && LlmErrorClassifier.IsTransportFailure(ex))
        {
            throw LlmErrorClassifier.FromTransportFailure(ex);
        }
    }

    private async Task<(HttpResponseMessage? Response, LlmApiException? Error)> TrySendOnceAsync(
        Func<HttpRequestMessage> createRequest,
        CancellationToken ct)
    {
        using var request = createRequest();
        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && LlmErrorClassifier.IsTransportFailure(ex))
        {
            return (null, LlmErrorClassifier.FromTransportFailure(ex));
        }

        if (response.IsSuccessStatusCode)
        {
            return (response, null);
        }

        using (response)
        {
            string body;
            try
            {
                body = await response.Content.ReadAsStringAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && LlmErrorClassifier.IsTransportFailure(ex))
            {
                body = string.Empty;
            }

            var retryAfter = LlmErrorClassifier.ReadRetryAfterHeader(response.Headers.RetryAfter, DateTimeOffset.UtcNow);
            return (null, LlmErrorClassifier.FromResponse((int)response.StatusCode, body, retryAfter));
        }
    }
}
