using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Services.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Application settings and LLM provider configuration (kv_store, llm_providers).</summary>
public sealed class SettingsRepository : ISettingsService
{
    private readonly SqliteConnectionFactory _db;
    private readonly ISecretProtector _secretProtector;

    public SettingsRepository(SqliteConnectionFactory db, ISecretProtector secretProtector)
    {
        _db = db;
        _secretProtector = secretProtector;
    }

    public Task<AppSettings> GetSettingsAsync(CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM kv_store WHERE key = 'app_settings';";
        var raw = cmd.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(raw))
        {
            var defaults = new AppSettings();
            return Task.FromResult(defaults);
        }

        var settings = JsonSerializer.Deserialize<AppSettings>(raw, SqliteJson.Options) ?? new AppSettings();
        return Task.FromResult(settings);
    }

    public Task<AppSettings> SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        var json = JsonSerializer.Serialize(settings, SqliteJson.Options);
        cmd.CommandText = """
            INSERT INTO kv_store (key, json_value, updated_at)
            VALUES ('app_settings', $json, $ts)
            ON CONFLICT(key) DO UPDATE SET json_value = $json, updated_at = $ts;
            """;
        cmd.Parameters.AddWithValue("$json", json);
        cmd.Parameters.AddWithValue("$ts", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
        return Task.FromResult(settings);
    }

    public Task<List<LlmProviderConfig>> GetProvidersAsync(CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM llm_providers ORDER BY updated_at ASC;";
        using var reader = cmd.ExecuteReader();
        var list = new List<LlmProviderConfig>();
        while (reader.Read())
        {
            var item = JsonSerializer.Deserialize<LlmProviderConfig>(reader.GetString(0), SqliteJson.Options);
            if (item is not null) list.Add(item);
        }
        reader.Close();

        foreach (var provider in list)
        {
            MigrateLegacySecret(conn, provider);
            // A model stored before the known-limits table existed still has the 32768 default.
            KnownModelLimits.ApplyTo(provider);
        }
        return Task.FromResult(list);
    }

    public async Task<LlmProviderConfig?> GetProviderAsync(string providerId, CancellationToken ct = default)
    {
        var all = await GetProvidersAsync(ct);
        return all.FirstOrDefault(p => p.Id == providerId);
    }

    public async Task<LlmProviderConfig> SaveProviderAsync(LlmProviderConfig provider, string? rawApiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(provider.Id))
        {
            provider.Id = "prov-" + Guid.NewGuid().ToString("N")[..8];
        }

        var existing = await GetProviderAsync(provider.Id, ct);
        if (rawApiKey is not null)
        {
            provider.EncryptedApiKey = string.IsNullOrWhiteSpace(rawApiKey)
                ? string.Empty
                : _secretProtector.Protect(rawApiKey.Trim());
        }
        else if (existing is not null)
        {
            provider.EncryptedApiKey = existing.EncryptedApiKey;
        }

        foreach (var m in provider.Models)
        {
            m.ProviderId = provider.Id;
        }
        KnownModelLimits.ApplyTo(provider);
        provider.UpdatedAtUtc = DateTime.UtcNow;

        using var conn = _db.OpenConnection();
        SqliteJson.UpsertRow(conn, "llm_providers", provider.Id, provider, hasTimestamp: true);
        return provider;
    }

    public Task DeleteProviderAsync(string providerId, CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM llm_providers WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", providerId);
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    public async Task<string> GetDecryptedApiKeyAsync(string providerId, CancellationToken ct = default)
    {
        var prov = await GetProviderAsync(providerId, ct);
        if (prov is null || string.IsNullOrWhiteSpace(prov.EncryptedApiKey))
        {
            return string.Empty;
        }
        return _secretProtector.Unprotect(prov.EncryptedApiKey);
    }

    /// <summary>
    /// Re-encrypts a key that is still stored in a superseded scheme and writes it back, so the weak copy leaves
    /// the database the first time the provider is read. If re-encryption fails the old record is kept: the key
    /// stays usable and the next read tries again.
    /// </summary>
    private void MigrateLegacySecret(SqliteConnection conn, LlmProviderConfig provider)
    {
        if (string.IsNullOrWhiteSpace(provider.EncryptedApiKey) ||
            !_secretProtector.NeedsReprotect(provider.EncryptedApiKey))
        {
            return;
        }

        var plain = _secretProtector.Unprotect(provider.EncryptedApiKey);
        if (plain.Length == 0)
        {
            return;
        }

        var legacy = provider.EncryptedApiKey;
        try
        {
            provider.EncryptedApiKey = _secretProtector.Protect(plain);
            using var cmd = conn.CreateCommand();
            // json_value only: updated_at orders the provider list and must not change.
            cmd.CommandText = "UPDATE llm_providers SET json_value = $json WHERE id = $id;";
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(provider, SqliteJson.Options));
            cmd.Parameters.AddWithValue("$id", provider.Id);
            cmd.ExecuteNonQuery();
        }
        catch (Exception ex) when (ex is InvalidOperationException or SqliteException)
        {
            provider.EncryptedApiKey = legacy;
        }
    }
}
