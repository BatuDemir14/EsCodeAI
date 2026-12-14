using System.Net;
using System.Net.Http.Headers;

namespace EsCode.Infrastructure.Web;

/// <summary>
/// Fetches one public web page for <c>web_fetch</c> with SSRF protection. Each hop (the first URL and every
/// redirect target) is checked by <see cref="WebUrlPolicy"/>, its host is resolved and every address checked by
/// <see cref="WebAddressGuard"/>, and the connection is made to exactly that checked address (pinned in
/// <see cref="SocketsHttpHandler.ConnectCallback"/>), so a DNS answer that changes between check and connect is
/// never used. Redirects are followed by hand (at most <see cref="WebFetchOptions.MaxRedirects"/>); no cookies,
/// credentials or proxy are used; only text types are read; the body is capped while it streams, after
/// decompression; and the whole fetch has one time limit.
/// </summary>
public sealed class WebPageFetcher
{
    private const string UserAgent = "EsCode-WebFetch/1.0 (+read-only documentation fetcher)";

    private readonly WebAddressGuard _guard;
    private readonly IWebConnector _connector;
    private readonly WebFetchOptions _options;

    public WebPageFetcher(WebAddressGuard guard, IWebConnector connector, WebFetchOptions options)
    {
        _guard = guard;
        _connector = connector;
        _options = options;
    }

    /// <summary>Fetches without asking anyone (callers that already decided the URL may be fetched).</summary>
    public Task<WebFetchOutcome> FetchAsync(string url, CancellationToken ct) => FetchAsync(url, authorizeHop: null, ct);

    /// <summary>
    /// Fetches <paramref name="url"/>. <paramref name="authorizeHop"/> is asked before every hop (the first URL and
    /// each redirect target) and before any network access for it, DNS included; it returns null to go on or the
    /// reason the hop is refused. Time spent in it does not count against <see cref="WebFetchOptions.Timeout"/>.
    /// </summary>
    public async Task<WebFetchOutcome> FetchAsync(
        string url,
        Func<Uri, bool, CancellationToken, Task<string?>>? authorizeHop,
        CancellationToken ct)
    {
        var uri = WebUrlPolicy.Validate(url, out var reason);
        if (uri is null) return WebFetchOutcome.Fail($"Blocked unsafe URL: {reason}");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var clock = new NetworkClock(timeout, _options.Timeout);
        try
        {
            return await FetchHopsAsync(uri, authorizeHop, clock, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return WebFetchOutcome.Fail($"Timed out after {_options.Timeout.TotalSeconds:0.#} s.", uri);
        }
        catch (HttpRequestException ex)
        {
            return WebFetchOutcome.Fail($"Request failed: {ex.Message}", uri);
        }
        catch (IOException ex)
        {
            return WebFetchOutcome.Fail($"Connection failed: {ex.Message}", uri);
        }
    }

    private async Task<WebFetchOutcome> FetchHopsAsync(
        Uri uri,
        Func<Uri, bool, CancellationToken, Task<string?>>? authorizeHop,
        NetworkClock clock,
        CancellationToken userCt)
    {
        for (int redirects = 0; ; redirects++)
        {
            // Literal blocked addresses are refused without asking; nothing for this hop touches the network
            // (not even DNS, which could carry data in the name) before the hop is authorised.
            var literalReason = _guard.CheckLiteral(uri);
            if (literalReason is not null) return WebFetchOutcome.Fail($"Blocked unsafe URL: {literalReason}", uri, redirects: redirects);
            if (authorizeHop is not null)
            {
                clock.Pause();
                var refusal = await authorizeHop(uri, redirects > 0, userCt);
                if (refusal is not null) return WebFetchOutcome.Fail(refusal, uri, redirects: redirects, notApproved: true);
            }
            var ct = clock.Resume();

            var (address, blockReason) = await _guard.ResolveAsync(uri, ct);
            if (address is null) return WebFetchOutcome.Fail($"Blocked unsafe URL: {blockReason}", uri, redirects: redirects);

            using var handler = CreateHandler(address);
            using var client = new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd(UserAgent);
            request.Headers.Accept.ParseAdd(WebContentTypes.AcceptHeader);

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            int status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                var location = response.Headers.Location;
                if (location is null) return WebFetchOutcome.Fail($"HTTP {status} without a Location header.", uri, status, redirects);
                if (redirects >= _options.MaxRedirects)
                {
                    return WebFetchOutcome.Fail($"Too many redirects (more than {_options.MaxRedirects}).", uri, status, redirects);
                }
                var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
                string redirectReason = "the URL is too long.";
                if (next.OriginalString.Length > WebUrlPolicy.MaxUrlLength || !WebUrlPolicy.CheckRedirect(uri, next, out redirectReason))
                {
                    return WebFetchOutcome.Fail($"Blocked unsafe redirect to {Shorten(next)}: {redirectReason}", uri, status, redirects);
                }
                uri = next;
                continue;
            }

            return await ReadBodyAsync(response, uri, status, redirects, ct);
        }
    }

    private async Task<WebFetchOutcome> ReadBodyAsync(HttpResponseMessage response, Uri uri, int status, int redirects, CancellationToken ct)
    {
        if (status is < 200 or >= 300)
        {
            return WebFetchOutcome.Fail($"HTTP {status} {response.ReasonPhrase}".TrimEnd(), uri, status, redirects);
        }

        MediaTypeHeaderValue? contentType = response.Content.Headers.ContentType;
        var mediaType = contentType?.MediaType;
        if (!WebContentTypes.IsAllowed(mediaType))
        {
            return WebFetchOutcome.Fail(
                $"Content type '{mediaType ?? "(none)"}' is not a text type; only text content is fetched.", uri, status, redirects);
        }

        long limit = _options.MaxResponseBytes;
        if (response.Content.Headers.ContentLength is long declared && declared > limit)
        {
            return WebFetchOutcome.Fail(TooLarge(), uri, status, redirects);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (true)
        {
            int read = await stream.ReadAsync(chunk, ct);
            if (read == 0) break;
            if (buffer.Length + read > limit) return WebFetchOutcome.Fail(TooLarge(), uri, status, redirects);
            buffer.Write(chunk, 0, read);
        }

        var bytes = buffer.ToArray();
        if (WebContentTypes.LooksBinary(bytes))
        {
            return WebFetchOutcome.Fail("The response looks binary; only text content is fetched.", uri, status, redirects);
        }

        bool isHtml = WebContentTypes.IsHtml(mediaType);
        var decoded = WebContentTypes.Decode(bytes, contentType?.CharSet, isHtml);
        var text = isHtml
            ? HtmlTextExtractor.ToText(decoded, _options.MaxTextChars)
            : HtmlTextExtractor.NormalizePlainText(decoded, _options.MaxTextChars);
        return new WebFetchOutcome(true, string.Empty, uri, status, mediaType!, text, redirects);
    }

    private SocketsHttpHandler CreateHandler(IPAddress pinned) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        Credentials = null,
        PreAuthenticate = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.Zero,
        MaxResponseHeadersLength = 64,
        ConnectTimeout = _options.Timeout,
        ConnectCallback = async (context, token) =>
        {
            // Defence in depth: the pinned address is checked again right before the socket opens.
            var reason = _guard.CheckAddress(pinned);
            if (reason is not null) throw new HttpRequestException($"Blocked address ({reason}).");
            return await _connector.ConnectAsync(new IPEndPoint(pinned, context.DnsEndPoint.Port), token);
        }
    };

    private string TooLarge() =>
        $"The response is larger than {_options.MaxResponseBytes / (1024 * 1024.0):0.#} MB; it was not fetched.";

    private static string Shorten(Uri uri)
    {
        var text = uri.GetLeftPart(UriPartial.Path);
        return text.Length <= 200 ? text : text[..200] + "…";
    }
}
