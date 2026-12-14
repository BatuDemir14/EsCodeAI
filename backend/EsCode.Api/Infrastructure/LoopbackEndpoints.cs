namespace EsCode.Api.Infrastructure;

/// <summary>Validates the addresses the server is asked to listen on: loopback only, never a public interface.</summary>
public static class LoopbackEndpoints
{
    public const string DefaultUrl = "http://127.0.0.1:5188";

    /// <summary>
    /// Returns the URLs to bind (from <c>--urls</c> / <c>ASPNETCORE_URLS</c>, or the default) and throws when any of
    /// them is not an <c>http://</c> loopback address, e.g. <c>http://0.0.0.0:5188</c> or <c>http://*:5188</c>.
    /// </summary>
    public static string[] Resolve(string? configuredUrls)
    {
        var urls = (configuredUrls ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (urls.Length == 0)
        {
            return [DefaultUrl];
        }

        foreach (var url in urls)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttp ||
                !LocalOrigins.IsLoopbackHost(uri.Host))
            {
                throw new InvalidOperationException(
                    $"EsCode.Api only listens on the loopback interface; refusing to bind '{url}'. " +
                    "Use http://127.0.0.1:<port>, http://localhost:<port> or http://[::1]:<port>.");
            }
        }

        return urls;
    }
}
