using System.Diagnostics;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Infrastructure.LanguageServers;
using EsCode.Tests.Agent;
using EsCode.Tests.Agent.Regression;

namespace EsCode.Tests.LanguageServers;

/// <summary>
/// End to end with the real <c>typescript-language-server</c> (CI installs it with npm in the backend job; skipped
/// with the reason shown where it is not installed). A scripted model writes a type error; the same tool result
/// carries the TypeScript error.
/// </summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class RealTypeScriptServerTests : IDisposable
{
    
    private AgentTestHost? _host;

    private static LanguageServerOptions Options() => new() { Servers = [LanguageServerCatalog.TypeScript] };

    [RequiresTypeScriptServerFact]
    public async Task WriteFile_WithATypeError_GetsTheTypeScriptErrorInTheSameToolResult()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i switch
        {
            0 => llm.Calls(("write_file", JsonSerializer.Serialize(new { path = "src/warmup.ts", content = "export const ok: number = 1;\n" }))),
            1 => llm.Calls(("write_file", JsonSerializer.Serialize(new { path = "src/a.ts", content = "export const count: number = \"three\";\n" }))),
            _ => FuncLlm.Text("Done; the files are written and summarised here.")
        });
        _host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm, languageServers: Options());
        await _host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_build");
        _host.WriteFile("tsconfig.json", "{ \"compilerOptions\": { \"strict\": true, \"noEmit\": true }, \"include\": [\"src\"] }");

        // The first write starts the server; its answer may miss the 3-second budget on a cold machine.
        // Wait until the server runs so the second write measures a warm server, as in a normal session.
        var run = await _host.RunTurnAsync(llm, "agent", "Write the files", onEvent: evt =>
        {
            if (evt.Type == "tool_result" && evt.Tool?.ToolName == "write_file") WaitUntilRunning();
        });
        var writes = run.ToolResults.Where(r => r.ToolName == "write_file").ToList();

        Assert.Null(run.Failure);
        Assert.Equal(2, writes.Count);
        Console.WriteLine($"[diagnostics timing] typescript-language-server: first write {writes[0].DurationMs} ms, second write {writes[1].DurationMs} ms");
        Assert.Contains("src/a.ts:1:14 2322 Type 'string' is not assignable to type 'number'.", writes[1].ResultContent);
        Assert.InRange(writes[1].DurationMs, 0, 3_500);
    }

    [RequiresTypeScriptServerFact]
    public async Task Manager_ColdStartAndWarmEdit_AreMeasured_AndStopLeavesNoProcess()
    {
        _host = new AgentTestHost(languageServers: Options());
        await _host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_build");
        _host.WriteFile("a.ts", "const n: number = 'x';\n");
        var manager = _host.Get<ILanguageServerManager>();

        var clock = Stopwatch.StartNew();
        var cold = await (await manager.SyncDocumentAsync(_host.Workspace, "a.ts", DiagnosticsTrigger.Editor)).NextPublish!.WaitAsync(TimeSpan.FromSeconds(60));
        var coldMs = clock.ElapsedMilliseconds;
        Assert.True(await Poll.UntilAsync(() => manager.GetDiagnostics(_host.Workspace, "a.ts").SelectMany(f => f.Diagnostics).Any(d => d.Code == "2322"), TimeSpan.FromSeconds(30)));

        _host.WriteFile("a.ts", "const n: number = 1;\nconst s: string = n;\n");
        clock.Restart();
        var warmSync = await manager.SyncDocumentAsync(_host.Workspace, "a.ts", DiagnosticsTrigger.Editor);
        Assert.True(await Poll.UntilAsync(() => manager.GetDiagnostics(_host.Workspace, "a.ts").SelectMany(f => f.Diagnostics).Any(d => d.Line == 2), TimeSpan.FromSeconds(30)));
        var warmMs = clock.ElapsedMilliseconds;
        Console.WriteLine($"[diagnostics timing] typescript-language-server: cold start to first publish {coldMs} ms ({cold.Count} item(s)), warm edit to semantic error {warmMs} ms");
        Assert.True(warmSync.Accepted);

        var pid = (await manager.GetStatusAsync(_host.Workspace)).Single().ProcessId!.Value;
        await manager.StopAsync(_host.Workspace);
        Assert.True(await Poll.UntilAsync(() => Poll.ProcessIsGone(pid)));
    }

    private void WaitUntilRunning()
    {
        var manager = _host!.Get<ILanguageServerManager>();
        Assert.True(Poll.UntilAsync(async () => (await manager.GetStatusAsync(_host.Workspace)).Single().State == LanguageServerStates.Running,
            TimeSpan.FromSeconds(60)).GetAwaiter().GetResult(), "typescript-language-server did not start");
    }

    public void Dispose() => _host?.Dispose();
}
