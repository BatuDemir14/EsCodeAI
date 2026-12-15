namespace EsCode.Infrastructure.Mcp;

/// <summary>Limits of the MCP client. The defaults are the product values; tests shorten the timeouts.</summary>
public sealed class McpRuntimeOptions
{
    /// <summary>Process start, <c>initialize</c> and <c>tools/list</c> together.</summary>
    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>One <c>tools/call</c>.</summary>
    public TimeSpan CallTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Wait before the one automatic restart of a crashed server.</summary>
    public TimeSpan RestartBackoff { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Automatic restarts after a crash; a manual restart resets the count.</summary>
    public int MaxAutoRestarts { get; init; } = 1;

    /// <summary>Text of a tool result that reaches the model; longer output is cut and the cut is stated.</summary>
    public int MaxOutputChars { get; init; } = 20_000;

    /// <summary>Serialized input schema of one tool; a tool with a larger schema is not offered.</summary>
    public int MaxSchemaChars { get; init; } = 16_384;

    /// <summary>Nesting depth of an input schema; a deeper schema is not offered.</summary>
    public int MaxSchemaDepth { get; init; } = 32;

    /// <summary>Tool description sent to the model (untrusted text).</summary>
    public int MaxDescriptionChars { get; init; } = 1_024;

    /// <summary>Tools taken from one server; the rest are listed as skipped.</summary>
    public int MaxToolsPerServer { get; init; } = 128;

    /// <summary>stderr lines kept per server for the panel.</summary>
    public int MaxLogLines { get; init; } = 200;

    /// <summary>One JSON-RPC message (a stdio line or an HTTP response body).</summary>
    public int MaxMessageBytes { get; init; } = 8 * 1024 * 1024;

    /// <summary>Size of a workspace <c>.mcp.json</c> that is read at all.</summary>
    public int MaxConfigFileBytes { get; init; } = 256 * 1024;
}
