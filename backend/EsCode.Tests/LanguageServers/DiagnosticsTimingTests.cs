using System.Diagnostics;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Tests.Agent;
using EsCode.Tests.Agent.Regression;

namespace EsCode.Tests.LanguageServers;

/// <summary>Wall-clock bounds: an unresponsive server never holds a write longer than the 3-second limit.</summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class DiagnosticsTimingTests : IDisposable
{
    private AgentTestHost? _host;

    [Theory]
    [InlineData("--hang")]   // never answers initialize
    [InlineData("--silent")] // runs, never publishes
    public async Task AnUnresponsiveServer_LetsWriteFileReturnWithin3Seconds_WithoutDiagnostics(string flag)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? llm.Calls(("write_file", JsonSerializer.Serialize(new { path = "a.ts", content = "ERROR" })))
            : FuncLlm.Text("Done, the file is written and summarised here."));
        _host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm, languageServers: FakeServer.Options(FakeServer.TypeScript(flag)));
        await _host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_build");

        var run = await _host.RunTurnAsync(llm, "agent", "Write it");

        Assert.Null(run.Failure);
        var result = Assert.Single(run.ToolResults, r => r.ToolName == "write_file");
        Assert.True(result.Success);
        Assert.DoesNotContain("<diagnostics", result.ResultContent);
        Assert.DoesNotContain(DiagnosticsPromptText.NoErrors, result.ResultContent);
        Assert.InRange(result.DurationMs, 0, 3_500);
    }

    [Fact]
    public async Task Measure_FakeServer_StartAndFirstDiagnostics()
    {
        _host = new AgentTestHost(languageServers: FakeServer.Options(FakeServer.TypeScript()));
        await _host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_build");
        _host.WriteFile("a.ts", "ERROR");
        var manager = _host.Get<ILanguageServerManager>();

        var clock = Stopwatch.StartNew();
        var cold = await (await manager.SyncDocumentAsync(_host.Workspace, "a.ts", DiagnosticsTrigger.Editor)).NextPublish!.WaitAsync(TimeSpan.FromSeconds(30));
        var coldMs = clock.ElapsedMilliseconds;
        clock.Restart();
        _host.WriteFile("a.ts", "ERROR\nERROR");
        var warm = await (await manager.SyncDocumentAsync(_host.Workspace, "a.ts", DiagnosticsTrigger.Editor)).NextPublish!.WaitAsync(TimeSpan.FromSeconds(30));
        var warmMs = clock.ElapsedMilliseconds;

        Assert.Single(cold);
        Assert.Equal(2, warm.Count);
        Console.WriteLine($"[diagnostics timing] fake server: cold start + first publish {coldMs} ms, warm re-publish {warmMs} ms");
        Assert.InRange(warmMs, 0, 3_000);
    }

    public void Dispose() => _host?.Dispose();
}
