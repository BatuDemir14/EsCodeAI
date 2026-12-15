namespace EsCode.Application.Models;

/// <summary>
/// The web search configuration as the app may see it: the active provider (<c>none</c> when search is off) and
/// which providers have a saved API key. Never contains a key, encrypted or not.
/// </summary>
public sealed record WebSearchSettingsView(string Provider, IReadOnlyList<string> ProvidersWithKey)
{
    public bool IsConfigured => Provider != WebSearchProviderIds.None && ProvidersWithKey.Contains(Provider);
}
