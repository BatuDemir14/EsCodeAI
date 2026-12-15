using System.Net;

namespace EsCode.Infrastructure.Web.Search;

/// <summary>
/// The HTTP client of the search providers: no redirects (a provider endpoint must not bounce the key elsewhere),
/// no cookies, a 15 s limit and a 1 MB cap on the response. Errors name the status only, never the body or the
/// request headers, so a key cannot end up in a message.
/// </summary>
public sealed class WebSearchHttp : IDisposable
{
    public const int MaxResponseBytes = 1024 * 1024;

    private readonly HttpClient _client;

    public WebSearchHttp()
        : this(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15)
        })
    {
    }

    public WebSearchHttp(HttpMessageHandler handler)
    {
        _client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
    }

    /// <summary>Sends the request and returns the body text, or throws <see cref="WebSearchException"/>.</summary>
    public async Task<string> SendAsync(HttpRequestMessage request, string providerName, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (HttpRequestException)
        {
            throw new WebSearchException($"{providerName} could not be reached.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new WebSearchException($"{providerName} did not answer within 15 s.");
        }

        using (response)
        {
            int status = (int)response.StatusCode;
            if (status is 401 or 403) throw new WebSearchException($"{providerName} rejected the API key (HTTP {status}).");
            if (status == 429) throw new WebSearchException($"{providerName} rate limit or quota reached (HTTP 429).");
            if (status is < 200 or >= 300) throw new WebSearchException($"{providerName} returned HTTP {status}.");
            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                throw new WebSearchException($"{providerName} returned an oversized response.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > MaxResponseBytes)
                {
                    throw new WebSearchException($"{providerName} returned an oversized response.");
                }
                buffer.Write(chunk, 0, read);
            }
            return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        }
    }

    public void Dispose() => _client.Dispose();
}
