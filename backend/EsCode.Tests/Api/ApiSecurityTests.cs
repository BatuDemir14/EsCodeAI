using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Api;

/// <summary>Session token, CORS and Host-header protection of the local API (issue #4).</summary>
public sealed class ApiSecurityTests : IClassFixture<EsCodeApiFactory>
{
    private readonly EsCodeApiFactory _factory;

    public ApiSecurityTests(EsCodeApiFactory factory)
    {
        _factory = factory;
    }

    private static object TerminalBody() => new { workspacePath = Path.GetTempPath(), command = "echo escode-auth" };

    [Fact]
    public async Task TerminalRun_WithoutToken_Returns401_AndDoesNotRun()
    {
        using var client = _factory.CreateAnonymousClient();

        var response = await client.PostAsJsonAsync("/api/terminal/run", TerminalBody());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().Scheme);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("escode-auth", body);
        using var doc = JsonDocument.Parse(body);
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task TerminalStream_WithoutToken_Returns401()
    {
        using var client = _factory.CreateAnonymousClient();

        var response = await client.PostAsJsonAsync("/api/terminal/stream", TerminalBody());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("escode-auth", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("Bearer", "wrong-session-token-0123456789abcdef0123456789abcdef")]
    [InlineData("Bearer", "test-session-token-0123456789abcdef0123456789abcdeX")]
    [InlineData("Bearer", "test-session-token")]
    [InlineData("Basic", EsCodeApiFactory.TestToken)]
    public async Task WrongTokenOrScheme_Returns401(string scheme, string value)
    {
        using var client = _factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(scheme, value);

        var response = await client.PostAsJsonAsync("/api/terminal/run", TerminalBody());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TokenInQueryString_IsNotAccepted()
    {
        using var client = _factory.CreateAnonymousClient();

        var response = await client.GetAsync(
            $"/api/settings?token={EsCodeApiFactory.TestToken}&access_token={EsCodeApiFactory.TestToken}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CorrectToken_IsAccepted()
    {
        using var client = _factory.CreateClient();

        var settings = await client.GetAsync("/api/settings");
        var terminal = await client.PostAsJsonAsync("/api/terminal/run", TerminalBody());

        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        Assert.Equal(HttpStatusCode.OK, terminal.StatusCode);
        Assert.Contains("escode-auth", await terminal.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Health_WithoutToken_Returns200_AndReportsNotAuthorized()
    {
        using var client = _factory.CreateAnonymousClient();

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        Assert.False(doc.RootElement.GetProperty("authorized").GetBoolean());
    }

    [Fact]
    public async Task Health_WithToken_ReportsAuthorized_SoALauncherCanRecogniseItsBackend()
    {
        using var client = _factory.CreateClient();

        using var doc = JsonDocument.Parse(await client.GetStringAsync("/api/health"));

        Assert.True(doc.RootElement.GetProperty("authorized").GetBoolean());
    }

    [Fact]
    public async Task EveryRouteExceptHealth_Returns401WithoutToken()
    {
        using var client = _factory.CreateAnonymousClient();
        var routes = _factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(s => s.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(m => (Method: m, Path: "/" + (e.RoutePattern.RawText ?? string.Empty).TrimStart('/'))))
            .Distinct()
            .ToArray();
        Assert.True(routes.Length > 20, "expected the full API surface");

        var open = new List<string>();
        foreach (var (method, path) in routes)
        {
            var concretePath = System.Text.RegularExpressions.Regex.Replace(path, @"\{[^}]+\}", "x");
            using var request = new HttpRequestMessage(new HttpMethod(method), concretePath);
            using var response = await client.SendAsync(request);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
            {
                open.Add($"{method} {path} -> {(int)response.StatusCode}");
            }
        }

        Assert.Equal(["GET /api/health -> 200"], open);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("http://127.0.0.1:5175")]
    [InlineData("http://localhost:5175")]
    public async Task AllowedOrigin_GetsCorsHeader(string origin)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
        request.Headers.TryAddWithoutValidation("Origin", origin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(origin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task AllowedOrigin_CanReadThe401_WhenTokenIsMissing()
    {
        using var client = _factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
        request.Headers.TryAddWithoutValidation("Origin", "null");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("null", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task Preflight_FromAllowedOrigin_PermitsAuthorizationHeader_WithoutToken()
    {
        using var client = _factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/terminal/stream");
        request.Headers.TryAddWithoutValidation("Origin", "http://127.0.0.1:5175");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "authorization,content-type");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("http://127.0.0.1:5175", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        var allowed = string.Join(",", response.Headers.GetValues("Access-Control-Allow-Headers"));
        Assert.Contains("authorization", allowed, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://127.0.0.1:5175.example.com")]
    [InlineData("http://localhost:3000")]
    [InlineData("https://127.0.0.1:5175")]
    [InlineData("file://")]
    public async Task ForeignOrigin_GetsNoCorsHeader_AndIsRejected_EvenWithValidToken(string origin)
    {
        using var client = _factory.CreateClient();
        foreach (var path in new[] { "/api/settings", "/api/health" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.TryAddWithoutValidation("Origin", origin);

            using var response = await client.SendAsync(request);

            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Fact]
    public async Task ForeignOrigin_Preflight_GetsNoCorsHeader()
    {
        using var client = _factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/terminal/run");
        request.Headers.TryAddWithoutValidation("Origin", "https://example.com");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "authorization,content-type");

        using var response = await client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Headers"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("evil.example:5188")]
    [InlineData("127.0.0.1.evil.example")]
    [InlineData("localhost.evil.example:5188")]
    [InlineData("192.168.1.10:5188")]
    [InlineData("0.0.0.0:5188")]
    public async Task ForeignHostHeader_IsRejected_EvenWithValidToken(string host)
    {
        using var client = _factory.CreateClient();
        foreach (var path in new[] { "/api/terminal/run", "/api/health" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Host = host;

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("127.0.0.1:5188")]
    [InlineData("localhost:5188")]
    [InlineData("localhost")]
    [InlineData("[::1]:5188")]
    public async Task LoopbackHostHeader_IsAccepted(string host)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
        request.Headers.Host = host;

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
