using System.Net;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// Message handler of the HTTP MCP client: requests may only go to the configured origin, redirects are never
/// followed (a 3xx is an error), and every response body is size-capped. TLS validation is the platform default and is
/// never relaxed.
/// </summary>
internal sealed class McpHttpGuardHandler : DelegatingHandler
{
    private readonly Uri _origin;
    private readonly long _maxResponseBytes;

    public McpHttpGuardHandler(HttpMessageHandler inner, Uri endpoint, long maxResponseBytes) : base(inner)
    {
        _origin = new Uri(endpoint.GetLeftPart(UriPartial.Authority));
        _maxResponseBytes = maxResponseBytes;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is null || Uri.Compare(new Uri(request.RequestUri.GetLeftPart(UriPartial.Authority)), _origin,
                UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
        {
            throw new HttpRequestException($"MCP isteği yapılandırılan sunucunun dışına gidemez: {request.RequestUri?.Host}");
        }

        var response = await base.SendAsync(request, cancellationToken);
        if ((int)response.StatusCode is >= 300 and < 400)
        {
            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException($"MCP sunucusu yönlendirme döndürdü ({(int)status}); yönlendirmeler izlenmez.", null, status);
        }

        if (response.Content.Headers.ContentLength is { } length && length > _maxResponseBytes)
        {
            response.Dispose();
            throw new HttpRequestException($"MCP sunucusunun yanıtı {_maxResponseBytes} bayt sınırını aşıyor.");
        }

        var original = response.Content;
        var limited = new StreamContent(new McpLimitedReadStream(await original.ReadAsStreamAsync(cancellationToken), _maxResponseBytes));
        foreach (var header in original.Headers) limited.Headers.TryAddWithoutValidation(header.Key, header.Value);
        response.Content = limited;
        return response;
    }

    /// <summary>The platform handler: no automatic redirects, no cookies, default certificate validation.</summary>
    public static HttpMessageHandler CreatePrimaryHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    };

    /// <summary>True for an absolute http(s) URL without user info.</summary>
    public static bool IsAllowedUrl(string url, out Uri? uri, out string? error)
    {
        uri = null;
        error = null;
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            error = "Yalnızca http:// veya https:// adresleri kullanılabilir.";
            return false;
        }
        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "Adreste kullanıcı adı/parola olamaz; başlık (header) kullanın.";
            return false;
        }
        uri = parsed;
        return true;
    }
}
