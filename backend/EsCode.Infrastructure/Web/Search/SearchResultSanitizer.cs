using EsCode.Application.Models;

namespace EsCode.Infrastructure.Web.Search;

/// <summary>
/// Normalises provider results: tags stripped from titles and snippets, lengths capped, and only absolute
/// http/https result URLs kept (a <c>javascript:</c> or <c>file:</c> link from a provider is dropped).
/// </summary>
public static class SearchResultSanitizer
{
    public const int MaxTitleChars = 200;
    public const int MaxSnippetChars = 500;

    public static WebSearchResult? Clean(string? title, string? url, string? snippet, string? published)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > WebUrlPolicy.MaxUrlLength ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }
        var cleanTitle = HtmlTextExtractor.StripInline(title, MaxTitleChars);
        return new WebSearchResult(
            cleanTitle.Length > 0 ? cleanTitle : uri.Host,
            uri.AbsoluteUri,
            HtmlTextExtractor.StripInline(snippet, MaxSnippetChars),
            string.IsNullOrWhiteSpace(published) ? null : HtmlTextExtractor.StripInline(published, 40));
    }
}
