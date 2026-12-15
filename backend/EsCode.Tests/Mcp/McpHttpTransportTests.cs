using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Mcp;
using EsCode.Tests.McpFakeServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Mcp;

/// <summary>
/// Streamable HTTP against the fake server hosted in memory (ASP.NET Core TestServer, no port): discovery and calls,
/// configured headers, no redirects, response size cap.
/// </summary>
public sealed class McpHttpTransportTests : IAsyncLifetime
{
    private WebApplication? _app;
    private readonly List<string?> _authorizationHeaders = [];

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services
            .AddMcpServer(o =>
            {
                var fake = FakeMcpServer.CreateOptions();
                o.ServerInfo = fake.ServerInfo;
                o.Handlers = fake.Handlers;
            })
            .WithHttpTransport(t => t.Stateless = true);
        _app = builder.Build();
        _app.Use(async (context, next) =>
        {
            lock (_authorizationHeaders) _authorizationHeaders.Add(context.Request.Headers.Authorization.ToString());
            await next();
        });
        _app.MapGet("/moved/mcp", () => Results.Redirect("https://elsewhere.example.test/mcp", permanent: false, preserveMethod: true));
        _app.MapPost("/moved/mcp", () => Results.Redirect("https://elsewhere.example.test/mcp", permanent: false, preserveMethod: true));
        _app.MapPost("/huge/mcp", () => Results.Text(new string('x', 200_000), "application/json"));
        _app.MapMcp("/mcp");
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
    }

    private McpManagerHarness Harness(int maxMessageBytes = 8 * 1024 * 1024)
    {
        var options = new McpRuntimeOptions
        {
            StartTimeout = TimeSpan.FromSeconds(15),
            CallTimeout = TimeSpan.FromSeconds(15),
            MaxMessageBytes = maxMessageBytes
        };
        return new McpManagerHarness(new McpTransportFactory(options, () => _app!.GetTestServer().CreateHandler()), options);
    }

    private static McpServerConfig Remote(string path) => new()
    {
        Name = "remote",
        Transport = McpServerConfig.TransportHttp,
        Url = "http://localhost" + path,
        Headers = new() { ["Authorization"] = "Bearer test-token-123" }
    };

    [Fact]
    public async Task Http_DiscoversAndCallsTools_SendingTheConfiguredHeader()
    {
        await using var h = Harness();
        var runtime = await h.StartUserServerAsync(Remote("/mcp"));

        Assert.Equal(McpServerState.Ready, runtime.State);
        Assert.Contains(runtime.Tools, t => t.Name == "echo");
        var echo = await runtime.CallAsync("echo", new() { ["text"] = "over http" }, CancellationToken.None);
        Assert.Equal("echo: over http", McpTestSupport.TextOf(echo));
        Assert.Contains(h.Manager.GetToolHandlers(null), t => t.Name == "mcp__remote__echo");
        lock (_authorizationHeaders) Assert.All(_authorizationHeaders, a => Assert.Equal("Bearer test-token-123", a));
    }

    [Fact]
    public async Task Http_RedirectIsNotFollowed()
    {
        await using var h = Harness();
        var runtime = await h.StartUserServerAsync(Remote("/moved/mcp"));

        Assert.Equal(McpServerState.Failed, runtime.State);
        Assert.Contains("yönlendirme", runtime.Error);
    }

    [Fact]
    public async Task Http_OversizedResponse_IsRefused()
    {
        await using var h = Harness(maxMessageBytes: 50_000);
        var runtime = await h.StartUserServerAsync(Remote("/huge/mcp"));

        Assert.Equal(McpServerState.Failed, runtime.State);
        Assert.Contains("sınır", runtime.Error);
    }

    [Fact]
    public async Task Http_RequestToAnotherOrigin_IsRefusedByTheGuard()
    {
        using var guard = new McpHttpGuardHandler(_app!.GetTestServer().CreateHandler(), new Uri("http://localhost/mcp"), 1000);
        using var client = new HttpClient(guard);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("http://other.example.test/mcp"));
        Assert.Contains("dışına", error.Message);
    }
}
