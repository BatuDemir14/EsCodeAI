using EsCode.Tests.McpFakeServer;
using ModelContextProtocol.Server;

// --hang: never answers (start timeout tests); --exit: exits at once with code 2; otherwise a normal server.
if (args.Contains("--hang"))
{
    await Console.In.ReadToEndAsync();
    await Task.Delay(Timeout.Infinite);
}

if (args.Contains("--exit"))
{
    Console.Error.WriteLine("fake server: exiting on purpose");
    return 2;
}

Console.Error.WriteLine("fake server: started");
if (Environment.GetEnvironmentVariable("FAKE_ECHO_TO_STDERR") is { Length: > 0 } echo)
{
    Console.Error.WriteLine("fake server: secret is " + echo);
}
var entry = typeof(FakeMcpServer).Assembly.Location;
await using var server = McpServer.Create(new StdioServerTransport("escode-fake"), FakeMcpServer.CreateOptions(entry));
await server.RunAsync();
return 0;
