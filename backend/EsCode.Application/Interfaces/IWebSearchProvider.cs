using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>
/// A web search API. Each implementation talks to one fixed endpoint with the key the user saved for it; the
/// host is never taken from the model or the user. Results are returned, never fetched.
/// </summary>
public interface IWebSearchProvider
{
    /// <summary>One of <see cref="WebSearchProviderIds"/>.</summary>
    string Id { get; }

    string DisplayName { get; }

    /// <summary>
    /// Searches for <paramref name="query"/>, at most <paramref name="count"/> results; when
    /// <paramref name="allowedDomains"/> is not empty the provider is asked to stay within those domains.
    /// </summary>
    Task<IReadOnlyList<WebSearchResult>> SearchAsync(
        string query,
        int count,
        IReadOnlyList<string> allowedDomains,
        CancellationToken ct = default);
}
