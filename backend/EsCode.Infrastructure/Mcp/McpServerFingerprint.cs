using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// Stable hashes for MCP servers: the fingerprint of what a server runs (an approval is bound to it, so any change
/// of command, arguments, environment, URL or headers needs a new approval) and the key of a workspace server.
/// </summary>
internal static class McpServerFingerprint
{
    public static string Compute(McpServerDefinition definition)
    {
        var canonical = JsonSerializer.Serialize(new object[]
        {
            definition.Transport,
            definition.Command,
            definition.Args,
            definition.Env.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new[] { p.Key, p.Value }).ToArray(),
            definition.Url,
            definition.Headers.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new[] { p.Key, p.Value }).ToArray(),
            definition.WorkspaceRoot ?? string.Empty
        });
        return Hash(canonical);
    }

    /// <summary>The key of a server from a workspace root's <c>.mcp.json</c>: the same root and name give the same key.</summary>
    public static string WorkspaceKey(string root, string name) =>
        "ws-" + Hash(NormalizeRoot(root) + "\0" + name)[..16];

    public static string NormalizeRoot(string root)
    {
        var full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? full.ToLowerInvariant() : full;
    }

    private static string Hash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
