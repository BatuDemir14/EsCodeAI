namespace EsCode.Infrastructure.Mcp;

/// <summary>Opens the transport of a server (starts the process of a stdio server). Tests replace it with in-process servers.</summary>
internal interface IMcpTransportFactory
{
    Task<McpTransportLease> ConnectAsync(McpServerDefinition definition, string workingDirectory, McpLogBuffer log, CancellationToken ct);
}
