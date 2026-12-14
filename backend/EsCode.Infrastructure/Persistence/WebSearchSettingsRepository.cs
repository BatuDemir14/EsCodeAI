using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Persistence;

/// <summary>
/// Web search configuration in <c>kv_store</c> (key <c>web_search_settings</c>): the active provider and, per
/// provider, the API key encrypted with <see cref="ISecretProtector"/>. The row is cached so the broker can ask
/// whether search is configured on every turn without a query.
/// </summary>
public sealed class WebSearchSettingsRepository : IWebSearchSettingsStore
{
    private const string Key = "web_search_settings";

    private readonly SqliteConnectionFactory _db;
    private readonly ISecretProtector _protector;
    private readonly object _gate = new();
    private StoredWebSearchSettings? _cache;

    public WebSearchSettingsRepository(SqliteConnectionFactory db, ISecretProtector protector)
    {
        _db = db;
        _protector = protector;
    }

    public WebSearchSettingsView Get()
    {
        lock (_gate)
        {
            return ToView(Load());
        }
    }

    public WebSearchSettingsView Save(string provider, string? apiKey)
    {
        if (!WebSearchProviderIds.IsKnown(provider))
        {
            throw new ArgumentException($"Unknown web search provider '{provider}'.", nameof(provider));
        }

        lock (_gate)
        {
            var current = Load();
            var keys = new Dictionary<string, string>(current.EncryptedKeys, StringComparer.Ordinal);
            if (apiKey is not null && provider != WebSearchProviderIds.None)
            {
                if (string.IsNullOrWhiteSpace(apiKey)) keys.Remove(provider);
                else keys[provider] = _protector.Protect(apiKey.Trim());
            }

            var updated = new StoredWebSearchSettings { Provider = provider, EncryptedKeys = keys };
            using var conn = _db.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO kv_store (key, json_value, updated_at)
                VALUES ($key, $json, $ts)
                ON CONFLICT(key) DO UPDATE SET json_value = $json, updated_at = $ts;
                """;
            cmd.Parameters.AddWithValue("$key", Key);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(updated, SqliteJson.Options));
            cmd.Parameters.AddWithValue("$ts", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
            _cache = updated;
            return ToView(updated);
        }
    }

    public string GetApiKey(string provider)
    {
        lock (_gate)
        {
            return Load().EncryptedKeys.TryGetValue(provider, out var encrypted) && encrypted.Length > 0
                ? _protector.Unprotect(encrypted)
                : string.Empty;
        }
    }

    private StoredWebSearchSettings Load()
    {
        if (_cache is not null) return _cache;
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM kv_store WHERE key = $key;";
        cmd.Parameters.AddWithValue("$key", Key);
        var raw = cmd.ExecuteScalar() as string;
        StoredWebSearchSettings? stored = null;
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                stored = JsonSerializer.Deserialize<StoredWebSearchSettings>(raw, SqliteJson.Options);
            }
            catch (JsonException)
            {
                stored = null;
            }
        }
        stored ??= new StoredWebSearchSettings();
        if (!WebSearchProviderIds.IsKnown(stored.Provider)) stored.Provider = WebSearchProviderIds.None;
        _cache = stored;
        return stored;
    }

    private static WebSearchSettingsView ToView(StoredWebSearchSettings stored) =>
        new(stored.Provider, WebSearchProviderIds.All.Where(p => stored.EncryptedKeys.ContainsKey(p)).ToList());
}
