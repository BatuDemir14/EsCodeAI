namespace EsCode.Api.Infrastructure;

/// <summary>The only places the desktop UI is served from, and the only names the API answers to.</summary>
public static class LocalOrigins
{
    /// <summary>
    /// <c>null</c> is what Chromium sends for the packaged app (loaded from <c>file://</c>); the two HTTP origins are
    /// the Vite dev server. Note that sandboxed frames on any site also send <c>null</c>, so this list alone is not
    /// an authentication boundary: the session token is.
    /// </summary>
    public static readonly string[] AllowedOrigins = ["null", "http://127.0.0.1:5175", "http://localhost:5175"];

    /// <summary>A packaged app has no dev server: only its <c>file://</c> page (origin <c>null</c>).</summary>
    public static readonly string[] PackagedOrigins = ["null"];

    private static readonly string[] LoopbackHosts = ["127.0.0.1", "localhost", "[::1]"];

    /// <summary>True for the host part of a <c>Host</c> header or URL that names this machine's loopback interface.</summary>
    public static bool IsLoopbackHost(string? host)
        => !string.IsNullOrEmpty(host) && LoopbackHosts.Contains(host, StringComparer.OrdinalIgnoreCase);
}
