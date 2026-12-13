using System.Net;
using System.Text.Json;
using EsCode.Api.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace EsCode.Tests.Api;

public sealed class ErrorHandlingTests : IClassFixture<EsCodeApiFactory>
{
    private readonly EsCodeApiFactory _factory;

    public ErrorHandlingTests(EsCodeApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task KnownRequestFailure_Returns400WithErrorBody()
    {
        using var client = _factory.CreateClient();
        var missing = Path.Combine(Path.GetTempPath(), $"escode-missing-{Guid.NewGuid():N}");

        var response = await client.GetAsync(
            $"/api/workspace/file?workspacePath={Uri.EscapeDataString(missing)}&path=nope.txt");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task UnknownDiffId_Returns400WithErrorBody()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsync("/api/diffs/does-not-exist/accept", content: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.TryGetProperty("error", out _));
    }

    [Fact]
    public async Task Health_IsUnaffected()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UnhandledException_Becomes500WithErrorBody()
    {
        var middleware = new UnhandledExceptionMiddleware(
            _ => throw new InvalidOperationException("boom"),
            NullLogger<UnhandledExceptionMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("boom", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task ClientAbort_IsNotReportedAsServerError()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var middleware = new UnhandledExceptionMiddleware(
            _ => throw new OperationCanceledException(),
            NullLogger<UnhandledExceptionMiddleware>.Instance);
        var context = new DefaultHttpContext { RequestAborted = cts.Token };

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }
}
