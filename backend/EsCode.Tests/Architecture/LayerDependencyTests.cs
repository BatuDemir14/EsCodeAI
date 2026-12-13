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
