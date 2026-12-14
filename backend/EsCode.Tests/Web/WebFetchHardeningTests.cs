using System.IO.Compression;
using System.Net;
using System.Text;
using EsCode.Infrastructure.Web;

namespace EsCode.Tests.Web;

/// <summary>
/// <c>web_fetch</c> against an in-memory HTTP server and a fake DNS resolver: no socket, port or real lookup.
/// </summary>
public sealed class WebFetchHardeningTests
{
    private const string PublicIp = "93.184.215.14";
    private const string OtherPublicIp = "151.101.1.69";

    private static WebPageFetcher Fetcher(IWebHostResolver resolver, InMemoryWebServer server, WebFetchOptions? options = null) =>
        new(new WebAddressGuard(resolver, () => []), server, options ?? new WebFetchOptions());

    private static FakeWebHostResolver Dns(params (string Host, string Ip)[] entries) =>
        new(entries.ToDictionary(e => e.Host, e => e.Ip, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public async Task PublicHtmlPage_IsFetched_AsReadableText_FromThePinnedAddress()
    {
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RespondTextAsync(
            output,
            "text/html; charset=utf-8",
            "<html><head><title>Docs</title><style>.x{color:red}</style></head><body><script>alert('x')</script><h1>Hello</h1><p>World &amp; more</p></body></html>",
            ct));
        var fetcher = Fetcher(Dns(("docs.example", PublicIp)), server);

        var outcome = await fetcher.FetchAsync("http://docs.example/page", CancellationToken.None);

        Assert.True(outcome.Success, outcome.Error);
        Assert.Contains("Hello", outcome.Text);
        Assert.Contains("World & more", outcome.Text);
        Assert.DoesNotContain("alert", outcome.Text);
        Assert.DoesNotContain("color:red", outcome.Text);
        var connection = Assert.Single(server.Connections);
        Assert.Equal(IPAddress.Parse(PublicIp), connection.Address);
        Assert.Equal(80, connection.Port);
        var request = Assert.Single(server.Requests);
        Assert.Equal("docs.example", request.Host);
        Assert.False(request.Headers.ContainsKey("Cookie"));
        Assert.False(request.Headers.ContainsKey("Authorization"));
    }

    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://localhost/")]
    [InlineData("http://10.0.0.1/admin")]
    public async Task RedirectFromPublicPage_ToInternalAddress_IsRefused_AndNeverRequested(string target)
    {
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RedirectAsync(output, target, ct: ct));
        var fetcher = Fetcher(Dns(("public.example", PublicIp)), server);

        var outcome = await fetcher.FetchAsync("http://public.example/start", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Contains("Blocked", outcome.Error);
        Assert.Single(server.Requests);
        Assert.All(server.Connections, c => Assert.Equal(IPAddress.Parse(PublicIp), c.Address));
    }

    [Fact]
    public async Task RedirectToHostThatResolvesToPrivateAddress_IsRefused()
    {
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RedirectAsync(output, "http://intranet.example/secret", ct: ct));
        var fetcher = Fetcher(Dns(("public.example", PublicIp), ("intranet.example", "192.168.0.10")), server);

        var outcome = await fetcher.FetchAsync("http://public.example/", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Contains("blocked address", outcome.Error);
        Assert.Single(server.Requests);
    }

    [Theory]
    [InlineData("10.1.2.3")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.1.1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:192.168.1.1")]
    public async Task DomainResolvingToPrivateAddress_IsRefused_WithoutConnecting(string ip)
    {
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RespondTextAsync(output, "text/plain", "secret", ct));
        var fetcher = Fetcher(Dns(("evil.example", ip)), server);

        var outcome = await fetcher.FetchAsync("https://evil.example/", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Contains("blocked address", outcome.Error);
        Assert.Empty(server.Connections);
    }

    [Fact]
    public async Task DnsRebinding_PublicOnCheckPrivateAfterwards_ConnectsOnlyToTheCheckedAddress()
    {
        // First answer public, every later answer private: a fetcher that resolved again at connect time
        // would end up on 127.0.0.1.
        var resolver = new FakeWebHostResolver((_, n) => [IPAddress.Parse(n == 0 ? PublicIp : "127.0.0.1")]);
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RespondTextAsync(output, "text/plain", "ok", ct));
        var fetcher = Fetcher(resolver, server);

        var outcome = await fetcher.FetchAsync("http://rebind.example/", CancellationToken.None);

        Assert.True(outcome.Success, outcome.Error);
        Assert.Single(resolver.Lookups);
        var connection = Assert.Single(server.Connections);
        Assert.Equal(IPAddress.Parse(PublicIp), connection.Address);
    }

    [Fact]
    public async Task DnsRebinding_OnRedirectToTheSameHost_IsCheckedAgain_AndRefused()
    {
        var resolver = new FakeWebHostResolver((_, n) => [IPAddress.Parse(n == 0 ? PublicIp : "169.254.169.254")]);
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RedirectAsync(output, "/again", ct: ct));
        var fetcher = Fetcher(resolver, server);

        var outcome = await fetcher.FetchAsync("http://rebind.example/", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Contains("link-local", outcome.Error);
        Assert.All(server.Connections, c => Assert.Equal(IPAddress.Parse(PublicIp), c.Address));
    }

    [Fact]
    public async Task RedirectChain_IsFollowedUpToFive_AndTheSixthIsRefused()
    {
        static InMemoryWebServer Chain(int hops) => new((req, output, ct) =>
        {
            int n = int.Parse(req.Target.TrimStart('/'));
            return n < hops
                ? InMemoryWebServer.RedirectAsync(output, $"http://{(n % 2 == 0 ? "b" : "a")}.example/{n + 1}", ct: ct)
                : InMemoryWebServer.RespondTextAsync(output, "text/plain", $"arrived after {n}", ct);
        });
        var dns = Dns(("a.example", PublicIp), ("b.example", OtherPublicIp));

        var five = await Fetcher(dns, Chain(5)).FetchAsync("http://a.example/0", CancellationToken.None);
        var sixServer = Chain(6);
        var six = await Fetcher(dns, sixServer).FetchAsync("http://a.example/0", CancellationToken.None);

        Assert.True(five.Success, five.Error);
        Assert.Contains("arrived after 5", five.Text);
        Assert.Equal(5, five.Redirects);
        Assert.False(six.Success);
        Assert.Contains("Too many redirects", six.Error);
        Assert.Equal(6, sixServer.Requests.Count);
    }

    [Fact]
    public async Task Redirects_DoNotCarryCookiesOrCredentials()
    {
        var server = new InMemoryWebServer((req, output, ct) => req.Target == "/first"
            ? InMemoryWebServer.RedirectAsync(output, "/second", new Dictionary<string, string> { ["Set-Cookie"] = "session=abc; Path=/" }, ct)
            : InMemoryWebServer.RespondTextAsync(output, "text/plain", "done", ct));
        var fetcher = Fetcher(Dns(("site.example", PublicIp)), server);

        var outcome = await fetcher.FetchAsync("http://site.example/first", CancellationToken.None);

        Assert.True(outcome.Success, outcome.Error);
        Assert.Equal(2, server.Requests.Count);
        Assert.All(server.Requests, r =>
        {
            Assert.False(r.Headers.ContainsKey("Cookie"));
            Assert.False(r.Headers.ContainsKey("Authorization"));
        });
    }

    [Fact]
    public async Task DeclaredSizeOverTwoMegabytes_IsRefused_BeforeTheBodyIsRead()
    {
        var server = new InMemoryWebServer(async (req, output, ct) =>
        {
            var head = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 3000000\r\nConnection: close\r\n\r\n";
            await output.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
            await output.WriteAsync(new byte[] { (byte)'a' }, ct);
            await output.FlushAsync(ct);
        });
        var fetcher = Fetcher(Dns(("big.example", PublicIp)), server);

        var outcome = await fetcher.FetchAsync("http://big.example/", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Contains("larger than 2 MB", outcome.Error);
    }

    [Fact]
    public async Task BodyWithoutLength_IsCappedWhileStreaming()
    {
        var server = new InMemoryWebServer(async (req, output, ct) =>
        {
            var head = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nConnection: close\r\n\r\n";
            await output.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
            var chunk = Encoding.ASCII.GetBytes(new string('a', 8192));
            for (int i = 0; i < 400; i++) // 3.2 MB, more than the 2 MB cap
            {
                await output.WriteAsync(chunk, ct);
            }
        });
        var fetcher = Fetcher(Dns(("stream.example", PublicIp)), server);

        var outcome = await fetcher.FetchAsync("http://stream.example/", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Contains("larger than 2 MB", outcome.Error);
    }

    [Fact]
    public async Task DecompressionBomb_IsRefused_ByTheDecompressedSize()
    {
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var block = Encoding.ASCII.GetBytes(new string('a', 64 * 1024));
            for (int i = 0; i < 160; i++) gzip.Write(block); // 10 MB of text
        }
        var body = compressed.ToArray();
        Assert.True(body.Length < 100 * 1024);
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RespondAsync(
            output, 200, "text/plain", body, new Dictionary<string, string> { ["Content-Encoding"] = "gzip" }, ct: ct));
        var fetcher = Fetcher(Dns(("bomb.example", PublicIp)), server);

        var outcome = await fetcher.FetchAsync("http://bomb.example/", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Contains("larger than 2 MB", outcome.Error);
    }

    [Theory]
    [InlineData("image/png")]
    [InlineData("application/octet-stream")]
    [InlineData("application/pdf")]
    [InlineData("application/zip")]
    [InlineData(null)]
    public async Task NonTextContentType_IsRefused(string? contentType)
    {
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RespondAsync(output, 200, contentType, [0x89, 0x50, 0x4e, 0x47], ct: ct));
        var fetcher = Fetcher(Dns(("bin.example", PublicIp)), server);

        var outcome = await fetcher.FetchAsync("http://bin.example/file", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Contains("not a text type", outcome.Error);
    }

    [Fact]
    public async Task BinaryBytes_DeclaredAsText_AreRefused()
    {
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RespondAsync(output, 200, "text/plain", [0x41, 0x00, 0x42, 0x00], ct: ct));
        var fetcher = Fetcher(Dns(("bin.example", PublicIp)), server);

        var outcome = await fetcher.FetchAsync("http://bin.example/", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Contains("binary", outcome.Error);
    }

    [Fact]
    public async Task ServerThatNeverAnswers_TimesOut()
    {
        var server = new InMemoryWebServer((req, output, ct) => Task.Delay(Timeout.Infinite, ct));
        var fetcher = Fetcher(Dns(("slow.example", PublicIp)), server, new WebFetchOptions { Timeout = TimeSpan.FromMilliseconds(200) });

        var outcome = await fetcher.FetchAsync("http://slow.example/", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Contains("Timed out", outcome.Error);
    }

    [Fact]
    public async Task HeaderCharset_IsUsedToDecode()
    {
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RespondAsync(
            output, 200, "text/plain; charset=iso-8859-1", [0x63, 0x61, 0x66, 0xE9], ct: ct));
        var fetcher = Fetcher(Dns(("latin.example", PublicIp)), server);

        var outcome = await fetcher.FetchAsync("http://latin.example/", CancellationToken.None);

        Assert.True(outcome.Success, outcome.Error);
        Assert.Equal("café", outcome.Text);
    }

    [Theory]
    [InlineData("ftp://example.com/file")]
    [InlineData("file:///etc/passwd")]
    [InlineData("http://example.com:8080/")]
    [InlineData("https://example.com:5188/")]
    [InlineData("http://user:pass@example.com/")]
    [InlineData("http://localhost/")]
    [InlineData("http://api.localhost/")]
    [InlineData("not a url")]
    public async Task UnsafeUrls_AreRefused_WithoutLookupOrConnection(string url)
    {
        var resolver = Dns(("example.com", PublicIp));
        var server = new InMemoryWebServer((req, output, ct) => InMemoryWebServer.RespondTextAsync(output, "text/plain", "x", ct));

        var outcome = await Fetcher(resolver, server).FetchAsync(url, CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.StartsWith("Blocked unsafe URL", outcome.Error);
        Assert.Empty(resolver.Lookups);
        Assert.Empty(server.Connections);
    }
}
