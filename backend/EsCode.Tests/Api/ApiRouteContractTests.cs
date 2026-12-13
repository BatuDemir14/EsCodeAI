using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Api;

/// <summary>
/// Pins the public HTTP surface. The desktop client depends on these verbs and paths, so any
/// difference from the snapshot is a breaking change that must be made deliberately:
/// run with ESCODE_UPDATE_SNAPSHOT=1 to accept a new surface and review the snapshot diff.
/// </summary>
public sealed class ApiRouteContractTests : IClassFixture<EsCodeApiFactory>
{
    private readonly EsCodeApiFactory _factory;

    public ApiRouteContractTests(EsCodeApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void Routes_MatchSnapshot()
    {
        var actual = DescribeRoutes();
        var snapshotPath = SnapshotPath();

        if (Environment.GetEnvironmentVariable("ESCODE_UPDATE_SNAPSHOT") == "1")
        {
            File.WriteAllLines(snapshotPath, actual);
        }

        Assert.True(File.Exists(snapshotPath), $"Missing route snapshot: {snapshotPath}");
        var expected = File.ReadAllLines(snapshotPath).Where(l => l.Length > 0).ToArray();
        Assert.Equal(expected, actual);
    }

    private string[] DescribeRoutes()
    {
        using var client = _factory.CreateClient();
        var sources = _factory.Services.GetServices<EndpointDataSource>();
        return sources
            .SelectMany(s => s.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e =>
            {
                var methods = e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"];
                var path = "/" + (e.RoutePattern.RawText ?? string.Empty).TrimStart('/');
                return methods.Select(m => $"{m} {path}");
            })
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x.Split(' ')[1], StringComparer.Ordinal)
            .ThenBy(x => x, StringComparer.Ordinal)
            .ToArray();
    }

    private static string SnapshotPath([CallerFilePath] string thisFile = "")
        => Path.Combine(Path.GetDirectoryName(thisFile)!, "api-routes.snapshot.txt");
}
