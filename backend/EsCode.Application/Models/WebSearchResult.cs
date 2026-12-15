namespace EsCode.Application.Models;

/// <summary>One web search hit as a provider returned it. All fields are untrusted text from the internet.</summary>
public sealed record WebSearchResult(string Title, string Url, string Snippet, string? Published = null);
