namespace EsCode.Infrastructure.LanguageServers;

/// <summary>Converts between local paths and the <c>file://</c> URIs of the protocol.</summary>
public static class LspUris
{
    public static string FromPath(string fullPath) => new Uri(Path.GetFullPath(fullPath)).AbsoluteUri;

    /// <summary>
    /// Local path of a <c>file://</c> URI, or null for any other scheme. Accepts the forms servers send back,
    /// e.g. <c>file:///c%3A/src/a.ts</c> (encoded drive colon) and <c>file:///C:/src/a.ts</c> on Windows.
    /// </summary>
    public static string? ToPath(string? uri, bool isWindows)
    {
        if (string.IsNullOrWhiteSpace(uri) || !uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;

        var rest = uri["file:".Length..];
        string? host = null;
        if (rest.StartsWith("//", StringComparison.Ordinal))
        {
            rest = rest[2..];
            int slash = rest.IndexOf('/', StringComparison.Ordinal);
            host = slash < 0 ? rest : rest[..slash];
            rest = slash < 0 ? "/" : rest[slash..];
        }

        string path;
        try
        {
            path = Uri.UnescapeDataString(rest);
        }
        catch (UriFormatException)
        {
            return null;
        }

        if (!isWindows)
        {
            return string.IsNullOrEmpty(host) || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? path : null;
        }

        if (!string.IsNullOrEmpty(host) && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + host + path.Replace('/', '\\');
        }
        if (path.Length >= 3 && path[0] == '/' && char.IsAsciiLetter(path[1]) && path[2] == ':')
        {
            path = path[1..];
        }
        return path.Replace('/', '\\');
    }
}
