using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Web.Search;

/// <summary>Brave Search API (<c>https://api.search.brave.com/res/v1/web/search</c>), key in <c>X-Subscription-Token</c>.</summary>
public sealed class BraveSearchProvider : IWebSearchProvider
{
    public const string Endpoint = "https://api.search.brave.com/res/v1/web/search";

    private readonly WebSearchHttp _http;
    private readonly IWebSearchSettingsStore _settings;

    public BraveSearchProvider(WebSearchHttp http, IWebSearchSettingsStore settings)
    {
        _http = http;
        _settings = settings;
    }

    public string Id => WebSearchProviderIds.Brave;
    public string DisplayName => "Brave Search";

    public async Task<IReadOnlyList<WebSearchResult>> SearchAsync(
        string query,
        int count,
        IReadOnlyList<string> allowedDomains,
        CancellationToken ct = default)
    {
        var key = _settings.GetApiKey(Id);
        if (key.Length == 0) throw new WebSearchException("No Brave Search API key is saved.");

        // Brave has no domain filter parameter; the site: operator does the same in the query.
        var fullQuery = allowedDomains.Count == 0
            ? query
            : $"{query} ({string.Join(" OR ", allowedDomains.Select(d => "site:" + d))})";
        var url = $"{Endpoint}?q={Uri.EscapeDataString(fullQuery)}&count={count}&text_decorations=false";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.TryAddWithoutValidation("X-Subscription-Token", key);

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
                !root.TryGetProperty("web", out var web) || web.ValueKind != JsonValueKind.Object ||
                !web.TryGetProperty("results", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return results;
            }
            foreach (var item in items.EnumerateArray())
            {
                var clean = SearchResultSanitizer.Clean(
                    Text(item, "title"), Text(item, "url"), Text(item, "description"), Text(item, "page_age") ?? Text(item, "age"));
                if (clean is not null) results.Add(clean);
            }
        }
        catch (JsonException)
        {
            throw new WebSearchException("Brave Search returned a response that could not be read.");
        }
        return results;
    }

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
