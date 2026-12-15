namespace EsCode.Infrastructure.Mcp;

/// <summary>A server could not be started; the message is shown to the user as the server's error.</summary>
internal sealed class McpStartException : Exception
{
    public McpStartException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
