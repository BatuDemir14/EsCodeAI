using System.Security.Cryptography;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// User-level MCP servers on top of the <c>mcp_servers</c> table: validates input, encrypts environment and header
/// values with <see cref="ISecretProtector"/> before they are stored, masks them on every read for the API and keeps
/// a stored secret when the masked placeholder is sent back.
/// </summary>
internal sealed class McpUserServerStore : IMcpServerConfigService
{
    private const int MaxNameLength = 64;

    private readonly IRulesSkillsService _rows;
    private readonly ISecretProtector _secrets;

    public McpUserServerStore(IRulesSkillsService rows, ISecretProtector secrets)
    {
        _rows = rows;
        _secrets = secrets;
    }

    public async Task<List<McpServerConfig>> GetMaskedAsync(CancellationToken ct = default) =>
        (await _rows.GetMcpServersAsync(ct)).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(Masked).ToList();

    public async Task<McpServerConfig> SaveAsync(McpServerConfig server, CancellationToken ct = default)
    {
        var all = await _rows.GetMcpServersAsync(ct);
        var existing = string.IsNullOrWhiteSpace(server.Id) ? null : all.FirstOrDefault(s => s.Id == server.Id);
        Validate(server, all);

        var stored = new McpServerConfig
        {
            Id = existing?.Id ?? (string.IsNullOrWhiteSpace(server.Id) ? "mcp-" + Guid.NewGuid().ToString("N")[..8] : server.Id.Trim()),
            Name = server.Name.Trim(),
            Transport = server.Transport,
            Command = server.Transport == McpServerConfig.TransportStdio ? server.Command.Trim() : string.Empty,
            Args = server.Transport == McpServerConfig.TransportStdio ? server.Args.ToList() : [],
            Env = server.Transport == McpServerConfig.TransportStdio ? ProtectAll(server.Env, existing?.Env) : [],
            Url = server.Transport == McpServerConfig.TransportHttp ? server.Url.Trim() : string.Empty,
            Headers = server.Transport == McpServerConfig.TransportHttp ? ProtectAll(server.Headers, existing?.Headers) : [],
            IsEnabled = server.IsEnabled,
            // Policies are changed through SetToolPolicyAsync; a save from an older client must not drop them.
            ToolPolicies = server.ToolPolicies is { Count: > 0 } ? server.ToolPolicies : existing?.ToolPolicies ?? []
        };
        await _rows.SaveMcpServerAsync(stored, ct);
        return Masked(stored);
    }

    public Task DeleteAsync(string id, CancellationToken ct = default) => _rows.DeleteMcpServerAsync(id, ct);

    public async Task<bool> SetToolPolicyAsync(string id, string toolName, McpToolPolicy policy, CancellationToken ct = default)
    {
        var server = (await _rows.GetMcpServersAsync(ct)).FirstOrDefault(s => s.Id == id);
        if (server is null) return false;
        server.ToolPolicies[toolName] = Normalize(policy);
        await _rows.SaveMcpServerAsync(server, ct);
        return true;
    }

    /// <summary>Decrypted definitions for the runtime. A secret that cannot be decrypted marks the server as failed.</summary>
    public async Task<List<McpServerDefinition>> LoadDefinitionsAsync(CancellationToken ct = default)
    {
        var result = new List<McpServerDefinition>();
        foreach (var server in await _rows.GetMcpServersAsync(ct))
        {
            string? error = null;
            Dictionary<string, string> Decrypt(Dictionary<string, string> values)
            {
                var plain = new Dictionary<string, string>();
                foreach (var (name, cipher) in values)
                {
                    try
                    {
                        plain[name] = string.IsNullOrEmpty(cipher) ? string.Empty : _secrets.Unprotect(cipher);
                    }
                    catch (Exception ex) when (ex is CryptographicException or FormatException or InvalidOperationException)
                    {
                        error = $"'{name}' gizli değeri çözülemedi; değeri yeniden girin.";
                    }
                }
                return plain;
            }

            var env = Decrypt(server.Env);
            var headers = Decrypt(server.Headers);
            result.Add(new McpServerDefinition
            {
                Key = server.Id,
                Name = server.Name,
                Source = McpServerDefinition.SourceUser,
                Transport = server.Transport,
                Command = server.Command,
                Args = server.Args,
                Env = env,
                Url = server.Url,
                Headers = headers,
                IsEnabled = server.IsEnabled,
                ToolPolicies = server.ToolPolicies,
                ConfigError = error
            });
        }
        return result.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Key, StringComparer.Ordinal).ToList();
    }

    private static void Validate(McpServerConfig server, List<McpServerConfig> all)
    {
        if (string.IsNullOrWhiteSpace(server.Name)) throw new ArgumentException("Sunucu adı gerekli.");
        if (server.Name.Trim().Length > MaxNameLength) throw new ArgumentException($"Sunucu adı en fazla {MaxNameLength} karakter olabilir.");
        if (all.Any(s => s.Id != server.Id && string.Equals(s.Name.Trim(), server.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"'{server.Name.Trim()}' adında bir MCP sunucusu zaten var.");

        server.Transport = (server.Transport ?? string.Empty).Trim().ToLowerInvariant();
        server.Args ??= [];
        server.Env ??= [];
        server.Headers ??= [];
        server.Command ??= string.Empty;
        server.Url ??= string.Empty;
        switch (server.Transport)
        {
            case McpServerConfig.TransportStdio:
                if (string.IsNullOrWhiteSpace(server.Command)) throw new ArgumentException("stdio sunucusu için komut gerekli.");
                if (server.Args.Any(a => a is null || a.Contains('\0'))) throw new ArgumentException("Geçersiz argüman.");
                foreach (var name in server.Env.Keys)
                {
                    if (McpProcessEnvironment.ValidateName(name) is { } envError) throw new ArgumentException(envError);
                }
                break;
            case McpServerConfig.TransportHttp:
                if (!McpHttpGuardHandler.IsAllowedUrl(server.Url, out _, out var urlError)) throw new ArgumentException(urlError);
                foreach (var name in server.Headers.Keys)
                {
                    if (string.IsNullOrWhiteSpace(name) || name.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == ':'))
                        throw new ArgumentException($"Geçersiz başlık adı: '{name}'.");
                }
                break;
            default:
                throw new ArgumentException("Taşıma 'stdio' ya da 'http' olmalı.");
        }
    }

    private Dictionary<string, string> ProtectAll(Dictionary<string, string> incoming, Dictionary<string, string>? existing)
    {
        var result = new Dictionary<string, string>();
        foreach (var (name, value) in incoming)
        {
            var key = name.Trim();
            if (value == IMcpServerConfigService.MaskedValue && existing is not null && existing.TryGetValue(key, out var kept))
            {
                result[key] = kept;
                continue;
            }
            result[key] = string.IsNullOrEmpty(value) ? string.Empty : _secrets.Protect(value);
        }
        return result;
    }

    private static McpServerConfig Masked(McpServerConfig server) => new()
    {
        Id = server.Id,
        Name = server.Name,
        Transport = server.Transport,
        Command = server.Command,
        Args = server.Args.ToList(),
        Env = server.Env.ToDictionary(p => p.Key, p => p.Value.Length == 0 ? string.Empty : IMcpServerConfigService.MaskedValue),
        Url = server.Url,
        Headers = server.Headers.ToDictionary(p => p.Key, p => p.Value.Length == 0 ? string.Empty : IMcpServerConfigService.MaskedValue),
        IsEnabled = server.IsEnabled,
        ToolPolicies = server.ToolPolicies
    };

    public static McpToolPolicy Normalize(McpToolPolicy policy) => new()
    {
        Approval = policy.Approval == McpToolPolicy.Always ? McpToolPolicy.Always : McpToolPolicy.Ask,
        ReadOnly = policy.ReadOnly
    };
}
