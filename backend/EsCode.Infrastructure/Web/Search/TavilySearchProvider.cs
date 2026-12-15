using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Web.Search;

/// <summary>Tavily Search API (<c>https://api.tavily.com/search</c>), key as a bearer token.</summary>
public sealed class TavilySearchProvider : IWebSearchProvider
{
    public const string Endpoint = "https://api.tavily.com/search";

    private readonly WebSearchHttp _http;
    private readonly IWebSearchSettingsStore _settings;

    public TavilySearchProvider(WebSearchHttp http, IWebSearchSettingsStore settings)
    {
        _http = http;
        _settings = settings;
    }

    public string Id => WebSearchProviderIds.Tavily;
    public string DisplayName => "Tavily";

    public async Task<IReadOnlyList<WebSearchResult>> SearchAsync(
        string query,
        int count,
        IReadOnlyList<string> allowedDomains,
        CancellationToken ct = default)
    {
        var key = _settings.GetApiKey(Id);
        if (key.Length == 0) throw new WebSearchException("No Tavily API key is saved.");

        var payload = JsonSerializer.Serialize(new
        {
            query,
            max_results = count,
            search_depth = "basic",
            include_answer = false,
            include_raw_content = false,
            include_domains = allowedDomains
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.Accept.ParseAdd("application/json");

        var body = await _http.SendAsync(request, DisplayName, ct);
        return Parse(body);
    }

    internal static IReadOnlyList<WebSearchResult> Parse(string body)
    {
        var results = new List<WebSearchResult>();
        try
        {
            var root = JsonElement.Parse(body);
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("results", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return results;
            }
            foreach (var item in items.EnumerateArray())
            {
                var clean = SearchResultSanitizer.Clean(
                    Text(item, "title"), Text(item, "url"), Text(item, "content"), Text(item, "published_date"));
                if (clean is not null) results.Add(clean);
            }
        }
        catch (JsonException)
        {
            throw new WebSearchException("Tavily returned a response that could not be read.");
        }
        return results;
    }

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
