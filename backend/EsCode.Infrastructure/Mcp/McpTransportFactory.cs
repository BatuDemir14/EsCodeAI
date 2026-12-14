using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// Real transports: stdio servers are started as child processes (<see cref="McpStdioProcess"/>) and spoken to over
/// their stdin/stdout; HTTP servers use Streamable HTTP through <see cref="McpHttpGuardHandler"/>.
/// </summary>
internal sealed class McpTransportFactory : IMcpTransportFactory
{
    private readonly McpRuntimeOptions _options;
    private readonly Func<HttpMessageHandler> _primaryHandler;

    public McpTransportFactory(McpRuntimeOptions options)
        : this(options, McpHttpGuardHandler.CreatePrimaryHandler)
    {
    }

    /// <param name="primaryHandler">The innermost HTTP handler (tests pass an in-memory server's handler).</param>
    public McpTransportFactory(McpRuntimeOptions options, Func<HttpMessageHandler> primaryHandler)
    {
        _options = options;
        _primaryHandler = primaryHandler;
    }

    public Task<McpTransportLease> ConnectAsync(
        McpServerDefinition definition,
        string workingDirectory,
        McpLogBuffer log,
        CancellationToken ct)
    {
        return Task.FromResult(definition.Transport == Domain.Entities.McpServerConfig.TransportHttp
            ? ConnectHttp(definition)
            : ConnectStdio(definition, workingDirectory, log));
    }

    private McpTransportLease ConnectStdio(McpServerDefinition definition, string workingDirectory, McpLogBuffer log)
    {
        var process = McpStdioProcess.Start(definition, workingDirectory, log, _options.MaxMessageBytes);
        var transport = new StreamClientTransport(process.Input, process.Output);
        return new McpTransportLease(transport, process);
    }

    private McpTransportLease ConnectHttp(McpServerDefinition definition)
    {
        if (!McpHttpGuardHandler.IsAllowedUrl(definition.Url, out var endpoint, out var error))
            throw new McpStartException(error!);

        var http = new HttpClient(new McpHttpGuardHandler(_primaryHandler(), endpoint!, _options.MaxMessageBytes))
        {
            Timeout = _options.CallTimeout + _options.StartTimeout
        };
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = endpoint!,
                Name = definition.Name,
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = definition.Headers.ToDictionary(p => p.Key, p => p.Value),
                ConnectionTimeout = _options.StartTimeout,
                EnableStandaloneGetStream = false,
                MaxReconnectionAttempts = 0
            },
            http,
            loggerFactory: null,
            ownsHttpClient: true);
        return new McpTransportLease(transport);
    }
}
