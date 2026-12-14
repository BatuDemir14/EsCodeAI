using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Stores which search provider <c>web_search</c> uses and the user's API key per provider, encrypted with the
/// app's secret protector. Keys go in through <see cref="Save"/> and out only through <see cref="GetApiKey"/>,
/// which the provider calls right before a request; no view contains them.
/// </summary>
public interface IWebSearchSettingsStore
{
    WebSearchSettingsView Get();

    /// <summary>
    /// Sets the active provider (<c>none</c> turns search off). <paramref name="apiKey"/>: null keeps the saved
    /// key of that provider, empty removes it, anything else replaces it.
    /// </summary>
    WebSearchSettingsView Save(string provider, string? apiKey);

    /// <summary>The decrypted key of a provider, or empty when none is saved.</summary>
    string GetApiKey(string provider);
}
