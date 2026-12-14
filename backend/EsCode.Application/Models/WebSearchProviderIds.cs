namespace EsCode.Application.Models;

/// <summary>Search providers the <c>web_search</c> tool can use.</summary>
public static class WebSearchProviderIds
{
    public const string None = "none";
    public const string Brave = "brave";
    public const string Tavily = "tavily";

    public static readonly IReadOnlyList<string> All = [Brave, Tavily];

    public static bool IsKnown(string? id) => id == None || All.Contains(id ?? string.Empty);
}
