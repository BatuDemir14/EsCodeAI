using System.Text.Json;
using EsCode.Application.Models;
using EsCode.Infrastructure.Hooks;

namespace EsCode.Tests.Hooks;

/// <summary>
/// The hook process itself: argument array, stdin, replaced environment, output cap, and the process-tree kill on
/// timeout and on cancellation (pids checked, on every OS: the helper is a Node script).
/// </summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class HookProcessRunnerTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "EsCodeHookRunner_" + Guid.NewGuid().ToString("N")[..10]);

    public HookProcessRunnerTests() => Directory.CreateDirectory(_temp);

    private HookProcessSpec Spec(string script, IEnumerable<string> args, string stdin = "{}", int timeoutMs = 20_000,
        Dictionary<string, string>? env = null) => new(
            "node",
            new[] { script }.Concat(args).ToList(),
            null,
            _temp,
            env ?? new Dictionary<string, string> { ["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? string.Empty },
            stdin,
            TimeSpan.FromMilliseconds(timeoutMs));

    [Fact]
    public async Task StdinArrives_ExitCodeAndOutputAreReported()
    {
        var script = HookTestSupport.WriteScript(_temp, "rec.js", HookTestSupport.RecorderScript);
        var outFile = Path.Combine(_temp, "out.jsonl");

        var result = await new HookProcessRunner().RunAsync(
            Spec(script, [outFile, "2", "reason on stderr", "text on stdout"], stdin: """{"event":"PreToolUse","x":"$(id); `id` | & ;"}"""));

        Assert.Null(result.StartError);
        Assert.Equal(2, result.ExitCode);
        Assert.Equal("reason on stderr", result.StandardError);
        Assert.Equal("text on stdout", result.StandardOutput);
        var run = Assert.Single(HookTestSupport.ReadRuns(outFile));
        Assert.Equal("$(id); `id` | & ;", run.GetProperty("stdin").GetProperty("x").GetString());
    }

    [Fact]
    public async Task TheEnvironmentIsReplaced_NotMerged()
    {
        var script = HookTestSupport.WriteScript(_temp, "rec.js", HookTestSupport.RecorderScript);
        var outFile = Path.Combine(_temp, "out.jsonl");
        var canary = "ESCODE_RUNNER_CANARY_" + Guid.NewGuid().ToString("N")[..8];
        Environment.SetEnvironmentVariable(canary, "leaked");
        try
        {
            await new HookProcessRunner().RunAsync(Spec(script, [outFile, "0"], env: new Dictionary<string, string>
            {
                ["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? string.Empty,
                ["ONLY_THIS"] = "yes"
            }));
        }
        finally
        {
            Environment.SetEnvironmentVariable(canary, null);
        }

        var env = Assert.Single(HookTestSupport.ReadRuns(outFile)).GetProperty("env");
        Assert.Equal("yes", env.GetProperty("ONLY_THIS").GetString());
        Assert.False(env.TryGetProperty(canary, out _));
    }

    [Fact]
    public async Task AMissingProgram_IsAStartError()
    {
        var result = await new HookProcessRunner().RunAsync(new HookProcessSpec(
            "escode-no-such-program-" + Guid.NewGuid().ToString("N")[..6], [], null, _temp,
            new Dictionary<string, string>(), "{}", TimeSpan.FromSeconds(5)));

        Assert.NotNull(result.StartError);
        Assert.Null(result.ExitCode);
    }

    [Fact]
    public async Task OutputIsCapped()
    {
        var script = HookTestSupport.WriteScript(_temp, "loud.js", "process.stdout.write('x'.repeat(200000));");

        var result = await new HookProcessRunner().RunAsync(Spec(script, []));

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.StandardOutput.Length < HookProcessRunner.MaxCapturedChars + 100);
        Assert.Contains("kısaltıldı", result.StandardOutput);
    }

    [Fact]
    public async Task ATimeout_KillsTheWholeProcessTree()
    {
        var script = HookTestSupport.WriteScript(_temp, "sleep.js", HookTestSupport.SleeperScript);
        var pidFile = Path.Combine(_temp, "pids.txt");
        var started = DateTime.UtcNow;

        var result = await new HookProcessRunner().RunAsync(Spec(script, [pidFile], timeoutMs: 3000));

        Assert.True(result.TimedOut);
        Assert.Null(result.ExitCode);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(20));
        await AssertTreeGoneAsync(pidFile);
    }

    [Fact]
    public async Task CancellingTheTurn_KillsTheWholeProcessTree()
    {
        var script = HookTestSupport.WriteScript(_temp, "sleep.js", HookTestSupport.SleeperScript);
        var pidFile = Path.Combine(_temp, "pids.txt");
        using var cts = new CancellationTokenSource();

        var running = new HookProcessRunner().RunAsync(Spec(script, [pidFile], timeoutMs: 60_000), cts.Token);
        Assert.True(await HookTestSupport.WaitUntilAsync(() => File.Exists(pidFile), TimeSpan.FromSeconds(15)));
        cts.Cancel();
        var result = await running;

        Assert.False(result.TimedOut);
        Assert.NotNull(result.StartError);
        await AssertTreeGoneAsync(pidFile);
    }

    private static async Task AssertTreeGoneAsync(string pidFile)
    {
        Assert.True(File.Exists(pidFile), "the hook never started its child");
        var pids = File.ReadAllText(pidFile).Split(' ').Select(int.Parse).ToArray();
        Assert.Equal(2, pids.Length);
        Assert.True(
            await HookTestSupport.WaitUntilAsync(() => pids.All(HookTestSupport.ProcessIsGone), TimeSpan.FromSeconds(10)),
            $"still running: {string.Join(", ", pids.Where(p => !HookTestSupport.ProcessIsGone(p)))}");
    }

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
