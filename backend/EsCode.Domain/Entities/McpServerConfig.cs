namespace EsCode.Domain.Entities;

/// <summary>
/// A user-level MCP server definition (trusted: the user typed it in the app). Values in <see cref="Env"/> and
/// <see cref="Headers"/> are stored encrypted (<c>ISecretProtector</c>) and are masked in every API response.
/// </summary>
public sealed class McpServerConfig
{
    public const string TransportStdio = "stdio";
    public const string TransportHttp = "http";

    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary><see cref="TransportStdio"/> or <see cref="TransportHttp"/> (Streamable HTTP).</summary>
    public string Transport { get; set; } = TransportStdio;

    /// <summary>stdio: the executable, started without a shell.</summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>stdio: the arguments, passed one by one (never joined into a command line).</summary>
    public List<string> Args { get; set; } = [];

    /// <summary>stdio: the only environment variables the server gets beyond a minimal base (PATH, HOME, ...).</summary>
    public Dictionary<string, string> Env { get; set; } = [];

    /// <summary>http: the http(s) endpoint.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>http: extra request headers (for example <c>Authorization</c>).</summary>
    public Dictionary<string, string> Headers { get; set; } = [];

    public bool IsEnabled { get; set; } = true;

    /// <summary>Per-tool settings, keyed by the tool's own name on the server.</summary>
    public Dictionary<string, McpToolPolicy> ToolPolicies { get; set; } = [];
}
