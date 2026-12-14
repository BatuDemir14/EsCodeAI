using EsCode.Application.Models;
using EsCode.Application.Services.Hooks;
using EsCode.Tests.Agent.Regression;

namespace EsCode.Tests.Hooks;

/// <summary>UserPromptSubmit and Stop hooks through whole turns (issue #16: "Stop kod 2 ile tur bir kez daha dönüyor ve 3 denemede duruyor").</summary>
public sealed class HookLifecycleTurnTests : IDisposable
{
    private const string Answer = "All done here.";
    private HookTurnHost? _host;

    private HookTurnHost Host() => _host = new HookTurnHost(new FuncLlm((i, _) => FuncLlm.Text($"{Answer} #{i}")));

    private static List<Domain.Models.HookRunInfo> HookLines(TurnRun run) =>
        run.Events.Where(e => e.Type == "hook").Select(e => e.Hook!).ToList();

    [Fact]
    public async Task Stop_Exit2_SendsTheTurnBackWithTheFeedback_AtMostThreeTimes()
    {
        var host = Host();
        var outFile = host.Out("stop");
        host.UserHooks((HookEvents.Stop, host.RecorderHook(outFile, exitCode: 2, stderr: "Tests are failing: fix them first.")));

        var run = await host.RunAsync();

        Assert.Null(run.Failure);
        Assert.Equal("done", run.Events[^1].Type);
        Assert.Equal(1 + HookTurnStep.MaxStopContinuations, run.LlmCalls);
        Assert.Equal(1 + HookTurnStep.MaxStopContinuations, HookTurnHost.Runs(outFile).Count);
        Assert.All(HookLines(run), l => Assert.Equal((HookEvents.Stop, HookOutcomes.Blocked), (l.Event, l.Outcome)));

        // Each answer goes back as the assistant's turn, followed by the hook's feedback as untrusted data.
        var messages = host.Llm.Requests[^1].Messages;
        int first = messages.FindIndex(m => m.Role == "assistant" && m.Content == $"{Answer} #0");
        Assert.True(first > 0);
        Assert.Equal("user", messages[first + 1].Role);
        Assert.Contains("<<<HOOK_OUTPUT\nTests are failing: fix them first.\nHOOK_OUTPUT>>>", messages[first + 1].Content);
        Assert.Equal(HookTurnStep.MaxStopContinuations, messages.Count(m => m.Content.Contains("A Stop hook asked you to continue", StringComparison.Ordinal)));
        Assert.Contains("Stop hook'u turu 3 kez sürdürdü", run.Text);
    }

    [Fact]
    public async Task Stop_Exit2_Once_GivesExactlyOneMoreRound()
    {
        var host = Host();
        var outFile = host.Out("stop");
        var script = HookTestSupport.WriteScript(host.Scripts, "once.js", """
            const fs = require('fs');
            const out = process.argv[2];
            let s = '';
            process.stdin.on('data', d => s += d).on('end', () => {
              const n = fs.existsSync(out) ? fs.readFileSync(out, 'utf8').split('\n').filter(Boolean).length : 0;
              fs.appendFileSync(out, JSON.stringify({ stdin: JSON.parse(s), env: {} }) + '\n');
              if (n === 0) { process.stderr.write('Run the tests once more.'); process.exitCode = 2; }
            });
            """);
        host.UserHooks((HookEvents.Stop, HookTestSupport.NodeHook(script, [outFile])));

        var run = await host.RunAsync();

        Assert.Equal(2, run.LlmCalls);
        Assert.Equal(2, HookTurnHost.Runs(outFile).Count);
        Assert.Equal([HookOutcomes.Blocked, HookOutcomes.Ok], HookLines(run).Select(l => l.Outcome));
        Assert.Equal("Stop", HookTurnHost.Stdin(HookTurnHost.Runs(outFile)[0]).GetProperty("event").GetString());
        Assert.Null(run.StopReason);
    }

    [Fact]
    public async Task Stop_Exit0_RunsOnce_AndTheTurnEnds()
    {
        var host = Host();
        var outFile = host.Out("stop");
        host.UserHooks((HookEvents.Stop, host.RecorderHook(outFile)));

        var run = await host.RunAsync();

        Assert.Equal(1, run.LlmCalls);
        Assert.Single(HookTurnHost.Runs(outFile));
        Assert.Equal("done", run.Events[^1].Type);
    }

    [Fact]
    public async Task UserPromptSubmit_Exit2_EndsTheTurnBeforeTheModelIsCalled()
    {
        var host = Host();
        var outFile = host.Out("prompt");
        host.UserHooks((HookEvents.UserPromptSubmit, host.RecorderHook(outFile, exitCode: 2, stderr: "No secrets in prompts.")));

        var run = await host.RunAsync(prompt: "deploy with key sk-123");

        Assert.Null(run.Failure);
        Assert.Equal(0, run.LlmCalls);
        var error = Assert.Single(run.TerminalEvents);
        Assert.Equal("error", error.Type);
        Assert.Contains("No secrets in prompts.", error.Text);
        var stdin = HookTurnHost.Stdin(Assert.Single(HookTurnHost.Runs(outFile)));
        Assert.Equal("UserPromptSubmit", stdin.GetProperty("event").GetString());
        Assert.Equal("deploy with key sk-123", stdin.GetProperty("prompt").GetString());
    }

    [Fact]
    public async Task UserPromptSubmit_Exit0_LetsTheTurnRun()
    {
        var host = Host();
        host.UserHooks((HookEvents.UserPromptSubmit, host.RecorderHook(host.Out("prompt"))));

        var run = await host.RunAsync();

        Assert.Equal(1, run.LlmCalls);
        Assert.Equal("done", run.Events[^1].Type);
        Assert.Equal(HookOutcomes.Ok, Assert.Single(HookLines(run)).Outcome);
    }

    [Fact]
    public async Task WithoutHooks_TheTurnHasNoHookEventsOrNotices()
    {
        var host = Host();

        var run = await host.RunAsync();

        Assert.DoesNotContain(run.Events, e => e.Type == "hook");
        Assert.DoesNotContain(run.Events, e => e.Type == "notice");
        Assert.Equal(1, run.LlmCalls);
    }

    public void Dispose() => _host?.Dispose();
}
