using System.Globalization;
using System.Net;

namespace EsCode.Infrastructure.Web;

/// <summary>
/// The key a <c>web_fetch</c> approval is given for: the exact host, lower case, without a trailing dot, with
/// international names in their ASCII (punycode) form. Approvals never widen to a parent or sibling domain, so
/// approving <c>alice.github.io</c> does not cover <c>bob.github.io</c>, and approving <c>example.com</c> does not
/// cover <c>api.example.com</c>. IP literals are their own key.
/// </summary>
public static class WebApprovalHost
{
    private static readonly IdnMapping Idn = new() { AllowUnassigned = false, UseStd3AsciiRules = true };

    /// <summary>The approval key of a URL's host.</summary>
    public static string From(Uri uri) => Normalize(uri.IdnHost) ?? uri.IdnHost.ToLowerInvariant();

    /// <summary>Normalises a host (or a URL / host the user typed); null when it is not a usable host name.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var h = input.Trim();
        if (h.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(h, UriKind.Absolute, out var uri)) return null;
            h = uri.IdnHost;
        }
        h = h.Split('/', 2)[0];
        if (h.StartsWith('['))
        {
            var close = h.IndexOf(']');
            h = close > 0 ? h[1..close] : h;
        }
        else if (h.Count(c => c == ':') == 1)
        {
            h = h.Split(':')[0];
        }
        h = h.TrimEnd('.');
        if (h.Length == 0) return null;
        if (IPAddress.TryParse(h, out var ip)) return ip.ToString();
        try
        {
            h = Idn.GetAscii(h).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }
        return h.Length <= 253 && h.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-') ? h : null;
    }
}
