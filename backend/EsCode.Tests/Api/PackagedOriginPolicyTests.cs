using System.Net;
using System.Net.Http.Json;
using EsCode.Api.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EsCode.Tests.Api;

/// <summary>Packaged desktop builds (issue #19): only the app's file:// page may call the API, never a dev server.</summary>
public sealed class PackagedOriginPolicyTests : IClassFixture<EsCodeApiFactory>
{
    private readonly EsCodeApiFactory _factory;

    public PackagedOriginPolicyTests(EsCodeApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void Packaged_AllowsOnlyTheFilePageOrigin()
    {
        var policy = LocalOriginPolicy.Create(packagedApp: true);

        Assert.True(policy.IsPackagedApp);
        Assert.Equal(["null"], policy.AllowedOrigins);
        Assert.True(policy.IsAllowedOrigin("null"));
        Assert.False(policy.IsAllowedOrigin("http://127.0.0.1:5175"));
        Assert.False(policy.IsAllowedOrigin("http://localhost:5175"));
        Assert.False(policy.IsAllowedOrigin(null));
    }

    [Fact]
    public void Development_KeepsTheDevServerOrigins()
    {
        var policy = LocalOriginPolicy.Create(packagedApp: false);

        Assert.False(policy.IsPackagedApp);
        Assert.True(policy.IsAllowedOrigin("null"));
        Assert.True(policy.IsAllowedOrigin("http://127.0.0.1:5175"));
        Assert.True(policy.IsAllowedOrigin("http://localhost:5175"));
        Assert.False(policy.IsAllowedOrigin("http://127.0.0.1:5176"));
    }

    [Theory]
    [InlineData("http://127.0.0.1:5175")]
    [InlineData("http://localhost:5175")]
    public async Task PackagedHost_RejectsDevServerOrigin_WithoutCorsHeader(string origin)
    {
        using var packaged = CreatePackagedFactory();
        using var client = packaged.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
        request.Headers.TryAddWithoutValidation("Origin", origin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task PackagedHost_AcceptsTheFilePage_AndStillRequiresTheToken()
    {
        using var packaged = CreatePackagedFactory();
        using var client = packaged.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
        request.Headers.TryAddWithoutValidation("Origin", "null");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("null", response.Headers.GetValues("Access-Control-Allow-Origin").Single());

        using var anonymous = packaged.CreateClient();
        anonymous.DefaultRequestHeaders.Authorization = null;
        using var unauthorized = await anonymous.GetAsync("/api/settings");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task Health_ReportsTheBuildVersion()
    {
        using var client = _factory.CreateClient();

        var health = await client.GetFromJsonAsync<HealthBody>("/api/health");

        Assert.NotNull(health);
        Assert.True(health.Authorized);
        Assert.False(string.IsNullOrWhiteSpace(health.Version));
        Assert.DoesNotContain('+', health.Version);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreatePackagedFactory()
        => _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<LocalOriginPolicy>();
            services.AddSingleton(LocalOriginPolicy.Create(packagedApp: true));
        }));

    private sealed record HealthBody(string Status, string Version, bool Authorized);
}
