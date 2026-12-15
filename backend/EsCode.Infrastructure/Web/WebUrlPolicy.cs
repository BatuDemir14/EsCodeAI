namespace EsCode.Infrastructure.Web;

/// <summary>
/// URL-level rules for <c>web_fetch</c>, applied to the first URL and to every redirect target: only
/// <c>http</c>/<c>https</c>, only the default ports 80 and 443, no user name or password in the URL, no
/// <c>localhost</c> names, and no downgrade from <c>https</c> to <c>http</c> on a redirect. Address checks come
/// after name resolution (see <see cref="WebAddressGuard"/>).
/// </summary>
public static class WebUrlPolicy
{
    public const int MaxUrlLength = 2048;

    /// <summary>Parses and checks a URL; returns null and a reason when it is refused.</summary>
    public static Uri? Validate(string? url, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(url) || url.Length > MaxUrlLength)
        {
            reason = "A non-empty URL of at most 2048 characters is required.";
            return null;
        }
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            reason = "The URL could not be parsed.";
            return null;
        }
        return Check(uri, out reason) ? uri : null;
    }

    /// <summary>Checks a redirect target: the same rules as <see cref="Validate"/>, plus no https→http downgrade.</summary>
    public static bool CheckRedirect(Uri from, Uri to, out string reason)
    {
        if (from.Scheme == Uri.UriSchemeHttps && to.Scheme != Uri.UriSchemeHttps)
        {
            reason = "Redirect from https to http refused (downgrade).";
            return false;
        }
        return Check(to, out reason);
    }

    private static bool Check(Uri uri, out string reason)
    {
        reason = string.Empty;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            reason = "Only http:// and https:// URLs are allowed.";
            return false;
        }
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            reason = "URLs with a user name or password are not allowed.";
            return false;
        }
        if (uri.Port != 80 && uri.Port != 443)
        {
            reason = "Only the default ports 80 and 443 are allowed.";
            return false;
        }
        var host = uri.IdnHost.TrimEnd('.');
        if (host.Length == 0 ||
            host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Loopback/localhost addresses are blocked (SSRF protection).";
            return false;
        }
        return true;
    }
}
