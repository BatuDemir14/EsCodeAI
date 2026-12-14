using System.Reflection;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Infrastructure;

namespace EsCode.Tests.Architecture;

/// <summary>Clean Architecture dependency rule: references only point inwards.</summary>
public sealed class LayerDependencyTests
{
    private static readonly Assembly Domain = typeof(ChatSession).Assembly;
    private static readonly Assembly Application = typeof(IAgentOrchestrator).Assembly;
    private static readonly Assembly Infrastructure = typeof(DependencyInjection).Assembly;
    private static readonly Assembly Api = typeof(Program).Assembly;
    private static readonly Assembly Benchmarks = typeof(EsCode.Benchmarks.BenchmarkCli).Assembly;

    private static string[] EsCodeReferences(Assembly assembly) => assembly
        .GetReferencedAssemblies()
        .Select(a => a.Name ?? string.Empty)
        .Where(n => n.StartsWith("EsCode.", StringComparison.Ordinal))
        .OrderBy(n => n, StringComparer.Ordinal)
        .ToArray();

    private static string[] AllReferences(Assembly assembly) => assembly
        .GetReferencedAssemblies()
        .Select(a => a.Name ?? string.Empty)
        .ToArray();

    [Fact]
    public void Domain_DependsOnNoOtherLayer()
        => Assert.Empty(EsCodeReferences(Domain));

    [Fact]
    public void Application_DependsOnlyOnDomain()
        => Assert.Equal(new[] { "EsCode.Domain" }, EsCodeReferences(Application));

    [Fact]
    public void Infrastructure_DependsOnApplicationAndDomain_NotOnApi()
    {
        var refs = EsCodeReferences(Infrastructure);
        Assert.Contains("EsCode.Application", refs);
        Assert.DoesNotContain("EsCode.Api", refs);
    }

    [Fact]
    public void Api_DependsOnApplication()
        => Assert.Contains("EsCode.Application", EsCodeReferences(Api));

    /// <summary>The benchmark runner composes the services in process: it never goes through the API or a web host.</summary>
    [Fact]
    public void Benchmarks_ComposeApplicationAndInfrastructure_WithoutApiOrWebHost()
    {
        var refs = EsCodeReferences(Benchmarks);
        Assert.Contains("EsCode.Application", refs);
        Assert.Contains("EsCode.Infrastructure", refs);
        Assert.DoesNotContain("EsCode.Api", refs);
        Assert.DoesNotContain(AllReferences(Benchmarks), name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("EsCode.Domain")]
    [InlineData("EsCode.Application")]
    [InlineData("EsCode.Infrastructure")]
    [InlineData("EsCode.Api")]
    public void NoProductionLayer_DependsOnBenchmarks(string layer)
    {
        var assembly = new[] { Domain, Application, Infrastructure, Api }.Single(a => a.GetName().Name == layer);
        Assert.DoesNotContain("EsCode.Benchmarks", EsCodeReferences(assembly));
    }

    [Theory]
    [InlineData("Microsoft.Data.Sqlite")]
    [InlineData("System.Net.Http")]
    [InlineData("Microsoft.AspNetCore.Mvc.Core")]
    public void Application_DoesNotUseInfrastructureTechnology(string forbidden)
        => Assert.DoesNotContain(forbidden, AllReferences(Application));

    [Theory]
    [InlineData("Microsoft.Data.Sqlite")]
    [InlineData("System.Net.Http")]
    public void Domain_DoesNotUseInfrastructureTechnology(string forbidden)
        => Assert.DoesNotContain(forbidden, AllReferences(Domain));
}
