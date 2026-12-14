using System.Text;
using System.Text.RegularExpressions;

namespace EsCode.Infrastructure.Web;

/// <summary>Which response types <c>web_fetch</c> reads (text only) and how their bytes are decoded.</summary>
public static class WebContentTypes
{
    public const string AcceptHeader =
        "text/html, application/xhtml+xml, text/plain, text/markdown, application/json, application/xml, text/xml;q=0.9, text/*;q=0.8";

    private static readonly HashSet<string> AllowedApplicationTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/xhtml+xml", "application/json", "application/ld+json", "application/xml",
        "application/rss+xml", "application/atom+xml", "application/markdown"
    };

    private static readonly Regex MetaCharset = new(
        @"<meta[^>]+charset\s*=\s*[""']?\s*([A-Za-z0-9_\-:.]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>True for text media types; binary types (images, PDFs, archives, octet streams) are refused.</summary>
    public static bool IsAllowed(string? mediaType) =>
        !string.IsNullOrWhiteSpace(mediaType) &&
        (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || AllowedApplicationTypes.Contains(mediaType));

    public static bool IsHtml(string? mediaType) =>
        string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mediaType, "application/xhtml+xml", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the bytes look binary (a NUL byte in the first 1024 bytes), whatever the declared type.</summary>
    public static bool LooksBinary(ReadOnlySpan<byte> body) => body[..Math.Min(body.Length, 1024)].Contains((byte)0);

    /// <summary>
    /// Decodes the body: a byte order mark wins, then the header charset, then an HTML <c>&lt;meta charset&gt;</c>,
    /// then UTF-8. Unknown charset names fall back to UTF-8 instead of failing.
    /// </summary>
    public static string Decode(byte[] body, string? headerCharset, bool isHtml)
    {
        var encoding = TryGetEncoding(headerCharset);
        if (encoding is null && isHtml)
        {
            var head = Encoding.ASCII.GetString(body, 0, Math.Min(body.Length, 2048));
            try
            {
                var m = MetaCharset.Match(head);
                if (m.Success) encoding = TryGetEncoding(m.Groups[1].Value);
            }
            catch (RegexMatchTimeoutException)
            {
                encoding = null;
            }
        }
        encoding ??= new UTF8Encoding(false);
        using var reader = new StreamReader(new MemoryStream(body), encoding, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static Encoding? TryGetEncoding(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        try
        {
            return Encoding.GetEncoding(name.Trim().Trim('"', '\''));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
