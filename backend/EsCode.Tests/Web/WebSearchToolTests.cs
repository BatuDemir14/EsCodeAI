using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Tools;
using EsCode.Infrastructure.Web;
using EsCode.Infrastructure.Web.Search;

namespace EsCode.Tests.Web;

public sealed class WebSearchToolTests
{
    private static (WebSearchTool Tool, FakeSearchHttpHandler Handler, InMemoryWebSearchSettings Settings) Create(int resultCount = 10)
    {
        var handler = new FakeSearchHttpHandler(FakeSearchHttpHandler.BraveJson(resultCount));
        var settings = new InMemoryWebSearchSettings();
        var http = new WebSearchHttp(handler);
        var providers = new IWebSearchProvider[] { new BraveSearchProvider(http, settings), new TavilySearchProvider(http, settings) };
        return (new WebSearchTool(providers, settings), handler, settings);
    }

    private static ToolExecutionContext Context(string? turnId = "turn-1") =>
        new(Path.GetTempPath(), new ModeProfile(), new AppSettings(), "session-1", turnId);

    [Fact]
    public void IsUnavailable_UntilAProviderAndItsKeyAreSaved()
    {
        var (tool, _, settings) = Create();
        Assert.False(tool.IsAvailable);

        settings.Save(WebSearchProviderIds.Brave, null);
        Assert.False(tool.IsAvailable); // provider chosen, no key

        settings.Save(WebSearchProviderIds.Brave, "k");
        Assert.True(tool.IsAvailable);

        settings.Save(WebSearchProviderIds.None, null);
        Assert.False(tool.IsAvailable); // turned off; the key stays saved
        Assert.Contains(WebSearchProviderIds.Brave, settings.Get().ProvidersWithKey);
    }

    [Fact]
    public async Task ReturnsAtMostEightResults_FramedAsUntrustedContent_WithoutFetchingThem()
    {
        var (tool, handler, settings) = Create(resultCount: 12);
        settings.Save(WebSearchProviderIds.Brave, "k");

        var result = await tool.ExecuteAsync("{\"query\":\"dotnet 10 release notes\"}", Context());

        Assert.True(result.Success, result.Output);
        Assert.Contains(UntrustedWebContent.Notice, result.Output);
        Assert.Contains("8. Result 8", result.Output);
        Assert.DoesNotContain("9. Result 9", result.Output);
        Assert.Contains("call web_fetch", result.Output);
        Assert.Single(handler.Requests); // only the provider was contacted, no result page
        Assert.Contains("\"resultCount\":8", result.DisplayJson);
        Assert.Contains("\"query\":\"dotnet 10 release notes\"", result.DisplayJson);
    }

    [Fact]
    public async Task AllowedDomains_AreValidated_AndResultsOutsideThemDropped()
    {
        var handler = new FakeSearchHttpHandler("""
            {"web":{"results":[
              {"title":"in","url":"https://learn.microsoft.com/a","description":"x"},
              {"title":"sub","url":"https://docs.learn.microsoft.com/b","description":"x"},
              {"title":"out","url":"https://learn.microsoft.com.evil.example/c","description":"x"}]}}
            """);
        var settings = new InMemoryWebSearchSettings();
        settings.Save(WebSearchProviderIds.Brave, "k");
        var tool = new WebSearchTool([new BraveSearchProvider(new WebSearchHttp(handler), settings)], settings);

        var ok = await tool.ExecuteAsync("{\"query\":\"q\",\"allowed_domains\":[\"https://Learn.Microsoft.com/\"]}", Context());
        var bad = await tool.ExecuteAsync("{\"query\":\"q\",\"allowed_domains\":[\"127.0.0.1:5188/x y\"]}", Context());

        Assert.True(ok.Success, ok.Output);
        Assert.Contains("https://learn.microsoft.com/a", ok.Output);
        Assert.Contains("https://docs.learn.microsoft.com/b", ok.Output);
        Assert.DoesNotContain("evil.example", ok.Output);
        Assert.False(bad.Success);
        Assert.Contains("Invalid domain", bad.Output);
    }

    [Fact]
    public async Task AtMostFiveSearchesPerTurn_AndANewTurnStartsAgain()
    {
        var (tool, handler, settings) = Create();
        settings.Save(WebSearchProviderIds.Brave, "k");

        var results = new List<ToolExecutionResult>();
        for (int i = 0; i < 7; i++)
        {
            results.Add(await tool.ExecuteAsync($"{{\"query\":\"q{i}\"}}", Context("turn-A")));
        }
        var nextTurn = await tool.ExecuteAsync("{\"query\":\"again\"}", Context("turn-B"));

        Assert.All(results.Take(5), r => Assert.True(r.Success, r.Output));
        Assert.All(results.Skip(5), r =>
        {
            Assert.False(r.Success);
            Assert.Contains("at most 5 searches per turn", r.Output);
        });
        Assert.True(nextTurn.Success);
        Assert.Equal(6, handler.Requests.Count);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"query\":\"   \"}")]
    [InlineData("{\"query\":42}")]
    [InlineData("not json")]
    public async Task InvalidArguments_AreRejected_WithoutCallingTheProvider(string args)
    {
        var (tool, handler, settings) = Create();
        settings.Save(WebSearchProviderIds.Brave, "k");

        var result = await tool.ExecuteAsync(args, Context());

        Assert.False(result.Success);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task QueryLongerThanTheLimit_IsRejected()
    {
        var (tool, handler, settings) = Create();
        settings.Save(WebSearchProviderIds.Brave, "k");

        var result = await tool.ExecuteAsync($"{{\"query\":\"{new string('a', 401)}\"}}", Context());

        Assert.False(result.Success);
        Assert.Empty(handler.Requests);
    }
}
