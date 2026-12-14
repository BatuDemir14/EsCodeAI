using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>
/// User-level MCP server definitions. Environment and header values are encrypted at rest; reads for the API are
/// masked, and a masked value sent back on save keeps the stored secret.
/// </summary>
public interface IMcpServerConfigService
{
    /// <summary>The placeholder that replaces every secret value in API responses.</summary>
    const string MaskedValue = "********";

    Task<List<McpServerConfig>> GetMaskedAsync(CancellationToken ct = default);

    /// <summary>Validates and stores; returns the masked result.</summary>
    Task<McpServerConfig> SaveAsync(McpServerConfig server, CancellationToken ct = default);

    Task DeleteAsync(string id, CancellationToken ct = default);

    Task<bool> SetToolPolicyAsync(string id, string toolName, McpToolPolicy policy, CancellationToken ct = default);
}
