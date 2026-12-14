using System.Net;

namespace EsCode.Infrastructure.Web;

/// <summary>
/// The key a <c>web_fetch</c> approval is given for: the registrable domain (eTLD+1) of a host, worked out with a
/// small built-in suffix list instead of the full Public Suffix List. A suffix counts as public when it is
/// <list type="bullet">
/// <item>a single top-level label (<c>com</c>, <c>dev</c>, <c>tr</c>),</item>
/// <item>a generic second-level label under a two-letter country code (<c>co.uk</c>, <c>com.tr</c>, <c>com.au</c>,
/// <c>co.jp</c>, <c>org.uk</c>, <c>gov.tr</c>, <c>ac.uk</c>, <c>ne.jp</c> …), or</item>
/// <item>one of the listed hosting platforms where every customer has their own subdomain (<c>github.io</c>,
/// <c>vercel.app</c>, <c>herokuapp.com</c> …), so approving one site there never approves all of them.</item>
/// </list>
/// A suffix outside these rules (for example a private registry the list does not know) makes the key wider than
/// the true registrable domain; it is never narrower than the host's last two labels. IP literals are their own key.
/// </summary>
public static class RegistrableDomain
{
    private static readonly HashSet<string> GenericSecondLevel = new(StringComparer.Ordinal)
    {
        "ac", "co", "com", "edu", "gen", "go", "gob", "gov", "gv", "info", "k12", "ltd", "me", "mil", "ne", "net",
        "nic", "nom", "or", "org", "plc", "sch", "web", "biz", "bel", "av", "bbs", "dr", "tv", "res", "pol", "tel"
    };

    private static readonly HashSet<string> PlatformSuffixes = new(StringComparer.Ordinal)
    {
        "github.io", "githubusercontent.com", "gitlab.io", "pages.dev", "workers.dev", "vercel.app", "netlify.app",
        "herokuapp.com", "appspot.com", "web.app", "firebaseapp.com", "azurewebsites.net", "cloudfront.net",
        "blogspot.com", "s3.amazonaws.com", "readthedocs.io", "glitch.me", "fly.dev", "onrender.com", "repl.co",
        "ngrok.io", "ngrok-free.app", "trycloudflare.com", "surge.sh", "now.sh", "deno.dev", "neocities.org"
    };

    /// <summary>The approval key of <paramref name="host"/> (lower case, no trailing dot).</summary>
    public static string From(string host)
    {
        var h = (host ?? string.Empty).Trim().TrimEnd('.').Trim('[', ']').ToLowerInvariant();
        if (h.Length == 0) return h;
        if (IPAddress.TryParse(h, out var ip)) return ip.ToString();

        var labels = h.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length <= 2) return string.Join('.', labels);

        int suffixLabels = 1;
        var lastTwo = $"{labels[^2]}.{labels[^1]}";
        var lastThree = $"{labels[^3]}.{lastTwo}";
        if (PlatformSuffixes.Contains(lastThree)) suffixLabels = 3;
        else if (PlatformSuffixes.Contains(lastTwo)) suffixLabels = 2;
        else if (labels[^1].Length == 2 && GenericSecondLevel.Contains(labels[^2])) suffixLabels = 2;

        int take = Math.Min(labels.Length, suffixLabels + 1);
        return string.Join('.', labels[^take..]);
    }

    /// <summary>Normalises a domain the user typed (scheme, path, port, <c>*.</c> and case removed); null if unusable.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var d = input.Trim().ToLowerInvariant();
        if (d.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(d, UriKind.Absolute, out var uri)) d = uri.IdnHost;
        d = d.Split('/', 2)[0];
        if (d.StartsWith("*.", StringComparison.Ordinal)) d = d[2..];
        if (!d.StartsWith('[') && d.Count(c => c == ':') == 1) d = d.Split(':')[0];
        d = d.TrimEnd('.');
        if (d.Length == 0 || d.Length > 253 || d.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':' or '[' or ']')))
        {
            return null;
        }
        return From(d);
    }
}
