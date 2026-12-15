using System.Net.Http.Json;
using EsCode.Infrastructure.Terminal;

namespace EsCode.Tests.Api;

public sealed class TerminalStreamTests : IClassFixture<EsCodeApiFactory>
{
    private readonly EsCodeApiFactory _factory;

    public TerminalStreamTests(EsCodeApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Service_ReportsOutputLinesAndExitCode()
    {
        var lines = new List<(string Type, string Text)>();
        var service = new ProcessTerminalStreamService();

        var exitCode = await service.RunAsync(Path.GetTempPath(), "echo escode-stream", (type, text) =>
        {
            lock (lines) lines.Add((type, text));
            return Task.CompletedTask;
        });

        Assert.Equal(0, exitCode);
        Assert.Contains(lines, l => l.Type == "stdout" && l.Text.Contains("escode-stream"));
    }

    [Fact]
    public async Task Service_ReturnsNullAndStopsProcess_WhenCancelled()
    {
        var sleepCommand = OperatingSystem.IsWindows() ? "Start-Sleep -Seconds 30" : "sleep 30";
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var service = new ProcessTerminalStreamService();

        var started = DateTime.UtcNow;
        var exitCode = await service.RunAsync(Path.GetTempPath(), sleepCommand, (_, _) => Task.CompletedTask, cts.Token);

        Assert.Null(exitCode);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Endpoint_StreamsStdoutThenExitEvent()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/terminal/stream",
            new { workspacePath = Path.GetTempPath(), command = "echo escode-sse" });
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("\"type\":\"stdout\"", body);
        Assert.Contains("escode-sse", body);
        Assert.Contains("\"type\":\"exit\"", body);
        Assert.Contains("\"exitCode\":0", body);
    }
}
