using System.Runtime.InteropServices;
using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Verification;

namespace EsCode.Benchmarks.Running;

/// <summary>Runs the selected tasks one after the other and collects the results of the run.</summary>
public sealed class BenchmarkRunner
{
    private readonly BenchmarkRunSettings _settings;

    public BenchmarkRunner(BenchmarkRunSettings settings) => _settings = settings;

    /// <summary>The task runs of the settings: in scripted mode one per scenario of each task, otherwise one per task.</summary>
    public IReadOnlyList<(BenchmarkTask Task, ScriptedScenario? Scenario)> Plan()
    {
        var plan = new List<(BenchmarkTask, ScriptedScenario?)>();
        foreach (var task in _settings.Tasks)
        {
            if (_settings.Mode == BenchmarkMode.Live)
            {
                plan.Add((task, null));
                continue;
            }

            var scenarios = BenchmarkTaskLoader.LoadScenarios(task);
            if (scenarios.All(s => s.Name != ScriptedScenario.SolveName))
            {
                throw new BenchmarkUsageException($"Task '{task.Id}' has no scripted/solve.json.");
            }
            plan.AddRange(scenarios.Select(s => (task, (ScriptedScenario?)s)));
        }
        return plan;
    }

    public async Task<BenchmarkResults> RunAsync(CancellationToken ct = default)
    {
        var startedAt = DateTime.UtcNow;
        var plan = Plan();
        var results = new List<TaskResult>();

        using var runRoot = BenchmarkRunRoot.Create();
        _settings.Sanitizer.AddPath(runRoot.Path, "<benchmark-temp>");
        var runner = new TaskRunner(runRoot, _settings);

        foreach (var (task, scenario) in plan)
        {
            ct.ThrowIfCancellationRequested();
            var result = await runner.RunAsync(task, scenario, ct);
            results.Add(result);
            _settings.Log?.Invoke(_settings.Sanitizer.Sanitize(ProgressLine(result)));
        }

        return new BenchmarkResults
        {
            Mode = _settings.Mode == BenchmarkMode.Live ? "live" : "scripted",
            RunnerCommit = RunnerCommit.Resolve(),
            ModelId = _settings.Target.ModelId,
            ProviderType = _settings.Target.ProviderLabel,
            StartedAtUtc = new DateTime(startedAt.Ticks - (startedAt.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc),
            PromptLanguage = _settings.Language,
            Platform = PlatformName(),
            Toolchains = FoundToolchains(),
            Totals = ResultsTotals.From(results),
            Tasks = results
        };
    }

    private static string ProgressLine(TaskResult result)
    {
        var verdict = result.Outcome == TaskResult.OutcomePassed ? "passed" : $"{result.Outcome} ({result.FailureCategory})";
        var expectation = result.ExpectationMet switch
        {
            true => " [as expected]",
            false => " [UNEXPECTED]",
            null => string.Empty
        };
        return $"  {result.Key,-40} {verdict}{expectation}  {result.DurationMs} ms";
    }

    private Dictionary<string, string> FoundToolchains()
    {
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in _settings.Tasks.Select(t => t.Toolchain).Distinct())
        {
            if (_settings.Toolchains.Find(name) is { } toolchain)
            {
                found[name] = toolchain.Version;
            }
        }
        return new Dictionary<string, string>(found);
    }

    private static string PlatformName()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return "windows";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return "macos";
        return "linux";
    }
}
