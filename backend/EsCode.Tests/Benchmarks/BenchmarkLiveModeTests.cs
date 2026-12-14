using System.Runtime.CompilerServices;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Benchmarks;
using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Live;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Running;
using EsCode.Benchmarks.Verification;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Benchmarks;

/// <summary>
/// Live mode without a provider: the model client is replaced, no request leaves the process and no real key
/// is used. Covers the confirmation gates, key handling and redaction, and the agent-code permission.
/// </summary>
public sealed class BenchmarkLiveModeTests : IDisposable
{
    private const string FakeKey = "sk-fake-BENCH-7Qx9Lm2Zr8Vt4Kp6";

    private static readonly bool HasNode = new ToolchainLocator().Find("node") is not null;

    private readonly string _out = Path.Combine(Path.GetTempPath(), "escode-bench-live-out-" + Guid.NewGuid().ToString("N")[..8]);

    private static Dictionary<string, string?> Environment(string keyVariable = "BENCH_FAKE_PROVIDER_KEY") => new()
    {
        [LiveProviderConfigLoader.ProviderVariable] = "openai",
        [LiveProviderConfigLoader.BaseUrlVariable] = "https://provider.invalid/v1",
        [LiveProviderConfigLoader.ModelVariable] = "fake-model",
        [LiveProviderConfigLoader.ApiKeyEnvVariable] = keyVariable,
        [keyVariable] = FakeKey,
        [LiveProviderConfigLoader.InputPriceVariable] = "2",
        [LiveProviderConfigLoader.OutputPriceVariable] = "10"
    };

    private static BenchmarkTask TaskById(string id) =>
        BenchmarkTaskLoader.LoadAll(BenchmarkTaskLoader.DefaultSuiteDirectory).Single(t => t.Id == id);

    private static ScriptedLlmClient SolveScript(BenchmarkTask task) => new(
        BenchmarkTaskLoader.LoadScenarios(task).Single(s => s.Name == ScriptedScenario.SolveName),
        task.ScriptedDirectory,
        new Dictionary<string, string>());

    [Fact]
    public async Task LiveMode_RunsNothing_UntilAgentCodeAndTheCostCeilingAreConfirmed()
    {
        var env = Environment();
        int modelCalls = 0;
        BenchmarkCli Cli(TextWriter console) => new(console, name => env.GetValueOrDefault(name))
        {
            ConfigureSettings = s => s with { LiveClientOverride = _ => { modelCalls++; return new ThrowingClient("unused"); } }
        };

        var first = new StringWriter();
        Assert.Equal(BenchmarkCli.ExitUsage, await Cli(first).RunAsync(["--mode", "live", "--yes", "--out", _out]));
        Assert.Contains("--allow-agent-code", first.ToString(), StringComparison.Ordinal);

        var second = new StringWriter();
        Assert.Equal(BenchmarkCli.ExitUsage, await Cli(second).RunAsync(["--mode", "live", "--allow-agent-code", "--out", _out]));
        Assert.Contains("--yes", second.ToString(), StringComparison.Ordinal);

        int taskCount = BenchmarkTaskLoader.LoadAll(BenchmarkTaskLoader.DefaultSuiteDirectory).Count;
        foreach (var text in new[] { first.ToString(), second.ToString() })
        {
            Assert.Contains($"Live run: {taskCount} task(s) with model fake-model", text, StringComparison.Ordinal);
            Assert.Contains("Token ceiling from the task caps:", text, StringComparison.Ordinal);
            Assert.Contains("Rough cost ceiling:", text, StringComparison.Ordinal);
            Assert.Contains("USD", text, StringComparison.Ordinal);
            Assert.Contains("UNSANDBOXED", text, StringComparison.Ordinal);
            Assert.Contains("with your user rights", text, StringComparison.Ordinal);
            Assert.Contains("Nothing was run.", text, StringComparison.Ordinal);
            Assert.DoesNotContain(FakeKey, text, StringComparison.Ordinal);
        }

        Assert.Equal(0, modelCalls);
        Assert.False(Directory.Exists(_out), "nothing may be written before the run is confirmed");
    }

    [Fact]
    public async Task TheKey_ReachesOnlyTheProviderRequest_AndIsRedactedEverywhereElse()
    {
        if (!HasNode) return; // toolchain missing on this machine: the task would be skipped before any model call

        var env = Environment();
        var removed = new List<string>();
        var keysSeenByProvider = new List<string>();
        var foundInDataDirectory = new List<string>();
        var console = new StringWriter();
        var cli = new BenchmarkCli(console, name => env.GetValueOrDefault(name), removed.Add)
        {
            ConfigureSettings = s => s with
            {
                LiveClientOverride = _ => new ThrowingClient($"401 Unauthorized: Incorrect API key provided: {FakeKey}.", keysSeenByProvider),
                Hooks = new BenchmarkRunHooks
                {
                    BeforeCleanup = context => foundInDataDirectory.AddRange(FilesContaining(context.Sandbox.Root, FakeKey))
                }
            }
        };

        var exit = await cli.RunAsync(["--mode", "live", "--yes", "--allow-agent-code", "--task", "todo-module", "--out", _out, "--keep-workspaces"]);

        Assert.Equal(BenchmarkCli.ExitOk, exit);
        Assert.Equal(new[] { FakeKey }, keysSeenByProvider.Distinct());
        Assert.Equal(new[] { "BENCH_FAKE_PROVIDER_KEY" }, removed);
        Assert.Empty(foundInDataDirectory);

        var resultsText = File.ReadAllText(Path.Combine(_out, ResultsJson.FileName));
        var reportText = File.ReadAllText(Path.Combine(_out, MarkdownReportWriter.FileName));
        foreach (var text in new[] { console.ToString(), resultsText, reportText })
        {
            Assert.DoesNotContain(FakeKey, text, StringComparison.Ordinal);
            Assert.DoesNotContain("sk-fake", text, StringComparison.Ordinal);
            Assert.DoesNotContain("provider.invalid", text, StringComparison.Ordinal);
            Assert.DoesNotContain("BENCH_FAKE_PROVIDER_KEY", text, StringComparison.Ordinal);
        }
        Assert.Empty(FilesContaining(_out, FakeKey));

        var task = Assert.Single(ResultsJson.Parse(resultsText).Tasks);
        Assert.Equal(FailureCategories.ModelError, task.FailureCategory);
        Assert.Equal(StopReasons.ModelError, task.StopReason);
        Assert.Null(task.Expected);
        Assert.Contains(task.Notes, n => n.Contains("Incorrect API key provided: " + ReportSanitizer.RedactedMarker, StringComparison.Ordinal));
        Assert.Contains(ReportSanitizer.RedactedMarker, reportText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALiveRun_ReportsCost_WhenThePriceIsKnown()
    {
        if (!HasNode) return; // toolchain missing on this machine

        var task = TaskById("todo-module");
        var env = Environment();
        var target = LiveProviderConfigLoader.CreateTarget(LiveProviderConfigLoader.FromEnvironment(n => env.GetValueOrDefault(n)), n => env.GetValueOrDefault(n));
        var results = await new BenchmarkRunner(new BenchmarkRunSettings
        {
            Mode = BenchmarkMode.Live,
            Tasks = [task],
            Target = target,
            AllowAgentCode = true,
            LiveClientOverride = SolveScript
        }).RunAsync();

        var result = Assert.Single(results.Tasks);
        Assert.True(result.Success, string.Join(" | ", result.Notes));
        Assert.Equal("live", results.Mode);
        Assert.Equal("fake-model", results.ModelId);
        Assert.Equal("openai-compatible", results.ProviderType);
        Assert.Null(result.Scenario);
        Assert.Null(result.ExpectationMet);

        var expected = decimal.Round((result.Tokens.Prompt * 2m + result.Tokens.Completion * 10m) / 1_000_000m, 6);
        Assert.Equal(expected, result.EstimatedCostUsd);
        Assert.True(result.EstimatedCostUsd > 0);
        Assert.Equal(result.EstimatedCostUsd, results.Totals.EstimatedCostUsd);
    }

    [Theory]
    [InlineData("todo-module", 0)] // the script only syntax-checks: nothing to deny, but the verification may not run
    [InlineData("refactor-report", 1)] // the script runs "node report.test.js": denied
    public async Task WithoutAgentCodePermission_NoAgentWrittenCodeRuns_AndTheTaskNeedsApproval(string taskId, int deniedCommands)
    {
        if (!HasNode) return; // toolchain missing on this machine

        var task = TaskById(taskId);
        bool verificationFilesAppeared = false;
        var results = await new BenchmarkRunner(new BenchmarkRunSettings
        {
            Mode = BenchmarkMode.Live,
            Tasks = [task],
            Target = ModelTarget.Scripted(),
            LiveClientOverride = SolveScript,
            Hooks = new BenchmarkRunHooks
            {
                BeforeCleanup = context => verificationFilesAppeared =
                    Directory.Exists(Path.Combine(context.Sandbox.Workspace, VerificationSpec.HiddenDirectoryName))
            }
        }).RunAsync();

        var result = Assert.Single(results.Tasks);
        Assert.False(result.Success);
        Assert.Equal(TaskResult.OutcomeFailed, result.Outcome);
        Assert.Equal(FailureCategories.ApprovalNeeded, result.FailureCategory);
        Assert.Equal(deniedCommands, result.ApprovalsDenied);
        Assert.Equal(0, result.VerificationDurationMs);
        Assert.False(verificationFilesAppeared);
        Assert.Contains(result.Notes, n => n.StartsWith("hidden verification not run", StringComparison.Ordinal));
        Assert.True(result.FilesChanged >= 1, "the agent's file writes are not affected");
    }

    [Fact]
    public void ProviderConfig_ComesFromEnvironmentOrFile_AndNeverHoldsTheKey()
    {
        var env = Environment();
        var target = LiveProviderConfigLoader.CreateTarget(LiveProviderConfigLoader.FromEnvironment(n => env.GetValueOrDefault(n)), n => env.GetValueOrDefault(n));
        Assert.Equal(FakeKey, target.ApiKey);
        Assert.Equal(LlmProviderKind.OpenAiCompatible, target.Provider.Kind);
        Assert.Equal(string.Empty, target.Provider.EncryptedApiKey);
        Assert.False(target.Provider.IsLocal);
        Assert.Equal(2m, target.Provider.Models[0].InputPricePerMTok);

        Directory.CreateDirectory(_out);
        var file = Path.Combine(_out, "provider.json");
        File.WriteAllText(file, """{ "providerType": "anthropic", "baseUrl": "https://provider.invalid", "modelId": "m", "apiKeyEnv": "BENCH_FAKE_PROVIDER_KEY" }""");
        var fromFile = LiveProviderConfigLoader.CreateTarget(LiveProviderConfigLoader.FromFile(file), n => env.GetValueOrDefault(n));
        Assert.Equal(LlmProviderKind.Anthropic, fromFile.Provider.Kind);
        Assert.Equal("anthropic", fromFile.ProviderLabel);
        Assert.Equal(FakeKey, fromFile.ApiKey);

        var local = LiveProviderConfigLoader.CreateTarget(
            new LiveProviderConfig { ProviderType = "openai", BaseUrl = "http://127.0.0.1:1234/v1", ModelId = "local" }, _ => null);
        Assert.Equal(string.Empty, local.ApiKey);
        Assert.True(local.Provider.IsLocal);
    }

    [Fact]
    public void ProviderConfig_Problems_AreReported_WithoutEchoingAPastedKey()
    {
        Directory.CreateDirectory(_out);
        var file = Path.Combine(_out, "with-key.json");
        File.WriteAllText(file, $$"""{ "providerType": "openai", "baseUrl": "https://provider.invalid/v1", "modelId": "m", "apiKey": "{{FakeKey}}" }""");

        var messages = new List<string>
        {
            Assert.Throws<BenchmarkUsageException>(() => LiveProviderConfigLoader.FromFile(file)).Message,
            Message(new LiveProviderConfig { ProviderType = "openai", BaseUrl = "https://provider.invalid/v1", ModelId = "m", ApiKeyEnv = FakeKey }),
            Message(new LiveProviderConfig { ProviderType = "openai", BaseUrl = "https://provider.invalid/v1", ModelId = "m", ApiKeyEnv = "sk_fake_looks_like_a_name" }),
            Message(new LiveProviderConfig { ProviderType = "openai", BaseUrl = "https://provider.invalid/v1", ModelId = "m" }),
            Message(new LiveProviderConfig { ProviderType = "openai", BaseUrl = $"https://user:{FakeKey}@provider.invalid/v1", ModelId = "m", ApiKeyEnv = "K" }),
            Message(new LiveProviderConfig { ProviderType = FakeKey, BaseUrl = "https://provider.invalid/v1", ModelId = "m", ApiKeyEnv = "K" }),
            Message(new LiveProviderConfig { ProviderType = "openai", BaseUrl = "ftp://provider.invalid", ModelId = "m", ApiKeyEnv = "K" }),
            Message(new LiveProviderConfig { ProviderType = "openai", BaseUrl = "https://provider.invalid/v1", ModelId = " ", ApiKeyEnv = "K" }),
            Message(new LiveProviderConfig())
        };

        Assert.Contains("must not be in the file", messages[0], StringComparison.Ordinal);
        Assert.Contains("not the key itself", messages[1], StringComparison.Ordinal);
        Assert.All(messages, m =>
        {
            Assert.DoesNotContain(FakeKey, m, StringComparison.Ordinal);
            Assert.DoesNotContain("sk_fake_looks_like_a_name", m, StringComparison.Ordinal);
        });

        static string Message(LiveProviderConfig config) =>
            Assert.Throws<BenchmarkUsageException>(() => LiveProviderConfigLoader.CreateTarget(config, _ => null)).Message;
    }

    [Fact]
    public void Estimate_IsTheSumOfTheCaps_AndUnknownWithoutAPrice()
    {
        var tasks = BenchmarkTaskLoader.LoadAll(BenchmarkTaskLoader.DefaultSuiteDirectory);
        var env = Environment();
        var priced = LiveProviderConfigLoader.CreateTarget(LiveProviderConfigLoader.FromEnvironment(n => env.GetValueOrDefault(n)), n => env.GetValueOrDefault(n));

        var estimate = LiveRunEstimate.For(tasks, priced);
        long tokens = tasks.Sum(t => (long)t.Limits.MaxTokens);
        Assert.Equal(tasks.Count, estimate.TaskCount);
        Assert.Equal(tokens, estimate.TokenCeiling);
        Assert.Equal(decimal.Round(tokens * 10m / 1_000_000m, 2), estimate.CostCeilingUsd);

        var unpriced = LiveRunEstimate.For(tasks, ModelTarget.Scripted());
        Assert.Null(unpriced.CostCeilingUsd);
        Assert.Contains(unpriced.Describe(ModelTarget.Scripted()), line => line.Contains("unknown", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("OPENAI_API_KEY", true)]
    [InlineData("GITHUB_TOKEN", true)]
    [InlineData("AWS_SECRET_ACCESS_KEY", true)]
    [InlineData("DB_PASSWORD", true)]
    [InlineData("SSH_AUTH_SOCK", true)]
    [InlineData("PATH", false)]
    [InlineData("HOME", false)]
    [InlineData("LANG", false)]
    public void EnvironmentScrubber_RecognisesSecretLookingNames(string name, bool secret)
        => Assert.Equal(secret, ProcessEnvironmentScrubber.LooksSecret(name));

    /// <summary>Files below <paramref name="directory"/> whose bytes contain the text (UTF-8 or UTF-16).</summary>
    private static List<string> FilesContaining(string directory, string text)
    {
        var found = new List<string>();
        if (!Directory.Exists(directory)) return found;

        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            byte[] bytes;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
            }

            if (System.Text.Encoding.Latin1.GetString(bytes).Contains(text, StringComparison.Ordinal) ||
                System.Text.Encoding.Unicode.GetString(bytes).Contains(text, StringComparison.Ordinal))
            {
                found.Add(Path.GetFileName(file));
            }
        }
        return found;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_out)) Directory.Delete(_out, recursive: true);
        }
        catch (IOException)
        {
            // Temp output; the OS cleans it up.
        }
    }

    /// <summary>A provider that rejects every request with an error text that quotes the key, as real ones do.</summary>
    private sealed class ThrowingClient(string message, List<string>? keysSeen = null) : ILlmClient
    {
        public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

        public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
            LlmCompletionRequest request,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            keysSeen?.Add(request.ApiKeyPlaintext);
            throw new InvalidOperationException(message);
#pragma warning disable CS0162 // Unreachable: the iterator needs a yield.
            yield break;
#pragma warning restore CS0162
        }

        public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new List<LlmModelInfo>());

        public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(
            LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
            Task.FromResult((false, "unused", 0L));
    }
}
