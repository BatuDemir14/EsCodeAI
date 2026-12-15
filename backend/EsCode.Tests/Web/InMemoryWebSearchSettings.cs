using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Tests.Web;

/// <summary>Web search settings held in memory (plain keys), for tool and provider tests.</summary>
internal sealed class InMemoryWebSearchSettings : IWebSearchSettingsStore
{
    private readonly Dictionary<string, string> _keys = new();
    private string _provider = WebSearchProviderIds.None;

    public WebSearchSettingsView Get() => new(_provider, _keys.Keys.ToList());

    public WebSearchSettingsView Save(string provider, string? apiKey)
    {
        _provider = provider;
        if (apiKey is not null)
        {
            if (apiKey.Length == 0) _keys.Remove(provider);
            else _keys[provider] = apiKey;
        }
        return Get();
    }

    public string GetApiKey(string provider) => _keys.TryGetValue(provider, out var k) ? k : string.Empty;
}
