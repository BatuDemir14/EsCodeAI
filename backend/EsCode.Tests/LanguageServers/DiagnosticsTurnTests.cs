using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Application.Services.Diagnostics;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.LanguageServers;
using EsCode.Tests.Agent;
using EsCode.Tests.Agent.Regression;

namespace EsCode.Tests.LanguageServers;

/// <summary>
/// Whole agent turns with a scripted model (no live model) and the fake language server: the errors of a written
/// file come back in the same tool result, stay out of the system prompt and of later turns, and a server that never
/// lets the errors go away cannot keep the agent in an endless fix loop.
/// </summary>
public sealed class DiagnosticsTurnTests : IDisposable
{
    private const string Answer = "The file is written and the result is summarised here for the user.";
    private AgentTestHost? _host;

    private async Task<AgentTestHost> HostAsync(FuncLlm llm, params string[] flags)
    {
        // These tests check what the agent is told, not how fast: a cold .NET process start on a busy Windows runner
        // took longer than the 3 s product default (DiagnosticsTimingTests covers the default bound).
        _host = new AgentTestHost(
            useScriptedVerifier: true,
            llmClient: llm,
            languageServers: FakeServer.Options(FakeServer.TypeScript(flags)),
            diagnosticsFeedback: new DiagnosticsFeedbackOptions { MaxWait = TimeSpan.FromSeconds(30) });
        await _host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_build");
        return _host;
    }

    private static string WriteArgs(string path, string content) => JsonSerializer.Serialize(new { path, content });

    [Fact]
    public async Task WriteFile_WithATypeError_ReturnsTheErrorInTheSameToolResult()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0
            ? llm.Calls(("write_file", WriteArgs("src/a.ts", "const x: number = 1;\nconst y: number = ERROR;\n")))
            : FuncLlm.Text(Answer));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, "agent", "Write the file");

        Assert.Null(run.Failure);
        var result = Assert.Single(run.ToolResults, r => r.ToolName == "write_file");
        Assert.True(result.Success);
        Assert.Contains(DiagnosticsPromptText.Preamble, result.ResultContent);
        Assert.Contains("<diagnostics errors=\"1\">\nsrc/a.ts:2:19 9999 Fake error on line 2\n</diagnostics>", result.ResultContent);

        // The model reads it in the very next request, as a tool message, never in the system prompt.
        var next = llm.Requests[1].Messages;
        Assert.Contains(next, m => m.Role == "tool" && m.Content.Contains("src/a.ts:2:19 9999 Fake error on line 2", StringComparison.Ordinal));
        Assert.DoesNotContain(next, m => m.Role == "system" && m.Content.Contains("Fake error", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BatchWrite_ReportsEveryFile_AndACleanEditSaysSo()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i switch
        {
            0 => llm.Calls(("batch_write_files", JsonSerializer.Serialize(new
            {
                files = new[] { new { path = "a.ts", content = "ERROR" }, new { path = "b.ts", content = "ok\nERROR" }, new { path = "notes.md", content = "ERROR" } }
            }))),
            1 => llm.Calls(("edit_file", JsonSerializer.Serialize(new { path = "a.ts", target = "ERROR", replacement = "fine" }))),
            _ => FuncLlm.Text(Answer)
        });
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, "agent", "Write the files");

        Assert.Null(run.Failure);
        var batch = run.ToolResults[0].ResultContent;
        Assert.Contains("<diagnostics errors=\"2\">", batch);
        Assert.Contains("a.ts:1:1 9999 Fake error on line 1", batch);
        Assert.Contains("b.ts:2:1 9999 Fake error on line 2", batch);
        Assert.DoesNotContain("notes.md:", batch);
        Assert.Contains(DiagnosticsPromptText.NoErrors, run.ToolResults[1].ResultContent);
    }

    [Fact]
    public async Task Diagnostics_AreTransient_TheNextTurnDoesNotSeeThem()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i == 0 ? llm.Calls(("write_file", WriteArgs("a.ts", "ERROR"))) : FuncLlm.Text(Answer));
        var host = await HostAsync(llm);
        var first = await host.RunTurnAsync(llm, "agent", "Write the file");
        int before = llm.Requests.Count;

        var second = await host.RunTurnAsync(llm, "agent", "Anything else?", sessionId: first.SessionId);

        Assert.Null(second.Failure);
        foreach (var request in llm.Requests.Skip(before))
        {
            Assert.DoesNotContain(request.Messages, m => m.Content.Contains("Fake error", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task ErrorsThatNeverGoAway_AndAModelFlippingBetweenTwoFixes_StopsAsFileOscillation()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => llm.Calls(("write_file", WriteArgs("a.ts", i % 2 == 0 ? "ERROR one" : "ERROR two"))));
        var host = await HostAsync(llm);

        var run = await host.RunTurnAsync(llm, "agent", "Fix the error");

        Assert.Null(run.Failure);
        Assert.Equal(TurnStopReasons.FileOscillation, run.StopReason);
        Assert.True(llm.Requests.Count <= 6, $"{llm.Requests.Count} model calls");
        Assert.All(run.ToolResults.Where(r => r.ToolName == "write_file"), r => Assert.Contains("Fake error", r.ResultContent));
    }

    [Fact]
    public async Task ErrorsThatNeverGoAway_AndAlwaysNewAttempts_StopAtTheRoundCap()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => llm.Calls(("write_file", WriteArgs("a.ts", $"ERROR attempt {i}"))));
        var host = await HostAsync(llm);
        await host.UpdateSettingsAsync(s => s.MaxModelRoundsPerTurn = 12);

        var run = await host.RunTurnAsync(llm, "agent", "Fix the error");

        Assert.Null(run.Failure);
        Assert.NotNull(run.StopReason);
        Assert.True(llm.Requests.Count <= 13, $"{llm.Requests.Count} model calls");
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("ask")]
    [InlineData(RegressionModes.CustomReader)]
    public async Task GetDiagnostics_InReadOnlyModes_StartsNothing_AndSaysWhy(string modeId)
    {
        var llm = new FuncLlm((_, _) => FuncLlm.Text(Answer));
        var host = await HostAsync(llm);
        await RegressionModes.RegisterCustomModesAsync(host);
        host.WriteFile("a.ts", "ERROR");
        var context = await LanguageServerManagerTests.ModeContextAsync(host, modeId);

        var record = await host.Get<IToolBroker>().ExecuteToolAsync(new LlmToolCall("c1", "get_diagnostics", "{\"path\":\"a.ts\"}"), context);

        Assert.True(record.Allowed && record.Success, record.ResultContent);
        Assert.Contains(LanguageServerSkipReasons.ModeMayNotStart, record.ResultContent);
        Assert.Contains("No errors or warnings reported.", record.ResultContent);
        var status = (await host.Get<ILanguageServerManager>().GetStatusAsync(host.Workspace)).Single();
        Assert.Null(status.ProcessId);
    }

    [Fact]
    public async Task GetDiagnostics_InAgentMode_ReturnsErrorsAndWarnings()
    {
        var llm = new FuncLlm((_, _) => FuncLlm.Text(Answer));
        var host = await HostAsync(llm);
        host.WriteFile("a.ts", "WARN\nERROR");
        var context = await LanguageServerManagerTests.ModeContextAsync(host, "agent");
        var broker = host.Get<IToolBroker>();

        var one = await broker.ExecuteToolAsync(new LlmToolCall("c1", "get_diagnostics", "{\"path\":\"a.ts\"}"), context);
        var all = await broker.ExecuteToolAsync(new LlmToolCall("c2", "get_diagnostics", "{}"), context);

        foreach (var record in new[] { one, all })
        {
            Assert.Contains("<diagnostics errors=\"1\" warnings=\"1\">\na.ts:2:1 error 9999 Fake error on line 2\na.ts:1:1 warning 8888 Fake warning on line 1\n</diagnostics>", record.ResultContent);
        }
    }

    public void Dispose() => _host?.Dispose();
}
