using System.Net;
using System.Text.Json;
using EsCode.Application.Models;
using EsCode.Infrastructure.Web.Search;

namespace EsCode.Tests.Web;

public sealed class WebSearchProviderTests
{
    private const string Key = "test-search-key-0123456789";

    [Fact]
    public async Task Brave_SendsTheQueryOnlyToItsFixedEndpoint_WithTheKeyInItsHeader()
    {
        var handler = new FakeSearchHttpHandler(FakeSearchHttpHandler.BraveJson(3));
        var settings = new InMemoryWebSearchSettings();
        settings.Save(WebSearchProviderIds.Brave, Key);
        var provider = new BraveSearchProvider(new WebSearchHttp(handler), settings);

        var results = await provider.SearchAsync("how to use https://evil.example/ & co", 8, ["learn.microsoft.com"]);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("api.search.brave.com", request.Uri.Host);
        Assert.Equal("https", request.Uri.Scheme);
        Assert.Equal("/res/v1/web/search", request.Uri.AbsolutePath);
        Assert.Equal(Key, request.Headers["X-Subscription-Token"]);
        Assert.Contains("count=8", request.Uri.Query);
        var q = Uri.UnescapeDataString(request.Uri.Query.Split('&')[0][3..]);
        Assert.Equal("how to use https://evil.example/ & co (site:learn.microsoft.com)", q);
        Assert.DoesNotContain(Key, request.Uri.ToString());

        Assert.Equal(3, results.Count);
        Assert.Equal("Result 1", results[0].Title);
        Assert.Equal("Snippet 1 & more", results[0].Snippet);
        Assert.Equal("https://docs.example/page1", results[0].Url);
        Assert.NotNull(results[0].Published);
    }

    [Fact]
    public async Task Tavily_PostsToItsFixedEndpoint_WithABearerKey_AndDomainFilter()
    {
        const string json = """
            {"results":[{"title":"T1","url":"https://a.example/1","content":"c1","published_date":"2026-02-01"},
                        {"title":"bad","url":"javascript:alert(1)","content":"x"},
                        {"title":"file","url":"file:///etc/passwd","content":"x"}]}
            """;
        var handler = new FakeSearchHttpHandler(json);
        var settings = new InMemoryWebSearchSettings();
        settings.Save(WebSearchProviderIds.Tavily, Key);
        var provider = new TavilySearchProvider(new WebSearchHttp(handler), settings);

        var results = await provider.SearchAsync("query", 5, ["a.example"]);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(new Uri(TavilySearchProvider.Endpoint), request.Uri);
        Assert.Equal("Bearer " + Key, request.Headers["Authorization"]);
        var body = JsonElement.Parse(request.Body);
        Assert.Equal("query", body.GetProperty("query").GetString());
        Assert.Equal(5, body.GetProperty("max_results").GetInt32());
        Assert.Equal("a.example", body.GetProperty("include_domains")[0].GetString());
        Assert.DoesNotContain(Key, request.Body);

        var only = Assert.Single(results);
        Assert.Equal("https://a.example/1", only.Url);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "rejected the API key")]
    [InlineData(HttpStatusCode.TooManyRequests, "rate limit")]
    [InlineData(HttpStatusCode.InternalServerError, "HTTP 500")]
    [InlineData(HttpStatusCode.Found, "HTTP 302")]
    public async Task ProviderErrors_NameTheStatusOnly_NeverTheKeyOrBody(HttpStatusCode status, string expected)
    {
        var handler = new FakeSearchHttpHandler(_ =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent($"echo {Key}") };
            response.Headers.Location = new Uri("https://elsewhere.example/steal");
            return response;
        });
        var settings = new InMemoryWebSearchSettings();
        settings.Save(WebSearchProviderIds.Brave, Key);
        var provider = new BraveSearchProvider(new WebSearchHttp(handler), settings);

        var ex = await Assert.ThrowsAsync<WebSearchException>(() => provider.SearchAsync("q", 8, []));

        Assert.Contains(expected, ex.Message);
        Assert.DoesNotContain(Key, ex.Message);
        Assert.Single(handler.Requests); // the redirect was not followed
    }

    [Fact]
    public async Task ProviderWithoutKey_DoesNotSendAnything()
    {
        var handler = new FakeSearchHttpHandler(FakeSearchHttpHandler.BraveJson(1));
        var provider = new BraveSearchProvider(new WebSearchHttp(handler), new InMemoryWebSearchSettings());

        await Assert.ThrowsAsync<WebSearchException>(() => provider.SearchAsync("q", 8, []));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task OversizedProviderResponse_IsRefused()
    {
        var huge = "{\"web\":{\"results\":[]},\"pad\":\"" + new string('a', WebSearchHttp.MaxResponseBytes) + "\"}";
        var settings = new InMemoryWebSearchSettings();
        settings.Save(WebSearchProviderIds.Brave, Key);
        var provider = new BraveSearchProvider(new WebSearchHttp(new FakeSearchHttpHandler(huge)), settings);

        var ex = await Assert.ThrowsAsync<WebSearchException>(() => provider.SearchAsync("q", 8, []));

        Assert.Contains("oversized", ex.Message);
    }
}
