using EsCode.Application.Models;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Row shape of the web search settings: the active provider and the encrypted key per provider.</summary>
public sealed class StoredWebSearchSettings
{
    public string Provider { get; set; } = WebSearchProviderIds.None;
    public Dictionary<string, string> EncryptedKeys { get; set; } = new(StringComparer.Ordinal);
}
