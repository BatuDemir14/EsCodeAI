namespace EsCode.Domain.Entities;

/// <summary>What the user decided for one MCP tool. The server's own annotations never set these.</summary>
public sealed class McpToolPolicy
{
    public const string Ask = "ask";
    public const string Always = "always";

    /// <summary><see cref="Ask"/> (default: every call asks) or <see cref="Always"/> (runs without asking).</summary>
    public string Approval { get; set; } = Ask;

    /// <summary>The user vouches that the tool only reads; only then is it offered in read-only modes (Plan, Ask).</summary>
    public bool ReadOnly { get; set; }
}
