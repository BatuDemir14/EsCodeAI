using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// A server as the runtime starts it: plain (decrypted) secrets, the resolved working directory and a fingerprint
/// of everything that decides what runs. Never serialized to the API or the logs.
/// </summary>
internal sealed record McpServerDefinition
{
    public const string SourceUser = "user";
    public const string SourceWorkspace = "workspace";

    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Source { get; init; }
    public required string Transport { get; init; }
    public string Command { get; init; } = string.Empty;
    public IReadOnlyList<string> Args { get; init; } = [];
    public IReadOnlyDictionary<string, string> Env { get; init; } = new Dictionary<string, string>();
    public string Url { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    public bool IsEnabled { get; init; } = true;

    /// <summary>The workspace root whose <c>.mcp.json</c> defined the server; null for user servers.</summary>
    public string? WorkspaceRoot { get; init; }

    public string ConfigPath { get; init; } = string.Empty;

    /// <summary>Set when the configuration is invalid; the server is then shown as failed and never started.</summary>
    public string? ConfigError { get; init; }

    public IReadOnlyDictionary<string, McpToolPolicy> ToolPolicies { get; init; } = new Dictionary<string, McpToolPolicy>();

    /// <summary>Hash of transport, command, arguments, environment, URL and headers (names and values).</summary>
    public string Fingerprint => McpServerFingerprint.Compute(this);

    public bool IsWorkspace => Source == SourceWorkspace;

    public McpToolPolicy PolicyFor(string toolName) =>
        ToolPolicies.TryGetValue(toolName, out var policy) ? policy : new McpToolPolicy();

    /// <summary>Every configured secret value, so it can be removed from logged stderr lines.</summary>
    public IEnumerable<string> SecretValues => Env.Values.Concat(Headers.Values).Where(v => v.Length >= 4);
}
