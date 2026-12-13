using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

/// <summary>
/// P2.1 — SSRF korumalı (localhost/private IP engelli), salt-okunur web sayfası okuma aracı.
/// </summary>
public sealed class WebFetchTool : IToolHandler
{
    private readonly HttpClient _http;
    public string Name => "web_fetch";
    public string Description => "Fetch readable text from a public HTTPS/HTTP documentation URL (blocks localhost/private IPs).";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.ReadFiles;
    public object ParametersSchema { get; } = new
    {
        type = "object",
        properties = new
        {
            url = new { type = "string", description = "Public http(s) URL to fetch." }
        },
        required = new[] { "url" }
    };

    public WebFetchTool(HttpClient http) => _http = http;

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);
        var url = doc.RootElement.TryGetProperty("url", out var u) ? u.GetString() ?? string.Empty : string.Empty;

        if (!IsSafePublicUrl(url, out var uri, out var reason))
        {
            return new ToolExecutionResult(false, false, $"Blocked unsafe URL: {reason}");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(12));

        using var resp = await _http.GetAsync(uri!, cts.Token);
        var raw = await resp.Content.ReadAsStringAsync(cts.Token);
        var plain = Regex.Replace(raw, "<[^>]+>", " ");
        plain = Regex.Replace(plain, @"\s+", " ").Trim();
        if (plain.Length > 6000) plain = plain[..6000] + "... (truncated)";

        return new ToolExecutionResult(true, resp.IsSuccessStatusCode, $"URL: {uri}\nStatus: {(int)resp.StatusCode}\n\n{plain}");
    }

    public static bool IsSafePublicUrl(string url, out Uri? parsed, out string reason)
    {
        parsed = null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            reason = "Only http:// or https:// URLs are allowed.";
            return false;
        }

        if (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Loopback/localhost addresses are blocked (SSRF protection).";
            return false;
        }

        if (IPAddress.TryParse(uri.Host, out var ip) && IsPrivateOrReserved(ip))
        {
            reason = "Private/reserved IP addresses are blocked (SSRF protection).";
            return false;
        }

        parsed = uri;
        reason = string.Empty;
        return true;
    }

    private static bool IsPrivateOrReserved(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10 ||
                   (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                   (b[0] == 192 && b[1] == 168) ||
                   (b[0] == 169 && b[1] == 254);
        }
        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal;
    }
}
