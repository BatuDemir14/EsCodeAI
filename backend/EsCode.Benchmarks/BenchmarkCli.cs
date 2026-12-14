using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Live;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Running;
using EsCode.Infrastructure.Persistence;

namespace EsCode.Benchmarks;

/// <summary>The command-line flow: options, task selection, the live-mode confirmation, the run and the report files.</summary>
public sealed class BenchmarkCli
{
    public const int ExitOk = 0;
    public const int ExitUnexpectedOutcome = 1;
    public const int ExitUsage = 2;

    private readonly TextWriter _out;
    private readonly Func<string, string?> _getVariable;
    private readonly ReportSanitizer _sanitizer = new();

    private readonly Action<string>? _removeVariable;

    /// <param name="getVariable">Reads an environment variable (replaceable in tests).</param>
    /// <param name="removeVariable">Called with the name of the key variable once the key is in memory.</param>
    public BenchmarkCli(TextWriter output, Func<string, string?>? getVariable = null, Action<string>? removeVariable = null)
    {
        _out = output;
        _getVariable = getVariable ?? Environment.GetEnvironmentVariable;
        _removeVariable = removeVariable;
    }

    /// <summary>Hooks and overrides for tests; the command line sets none.</summary>
    public Func<BenchmarkRunSettings, BenchmarkRunSettings>? ConfigureSettings { get; init; }

    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken ct = default)
    {
        try
        {
            return await RunCoreAsync(BenchmarkOptions.Parse(args), ct);
        }
        catch (BenchmarkUsageException ex)
        {
            Print("error: " + ex.Message);
            return ExitUsage;
        }
        catch (BenchmarkIsolationException ex)
        {
            Print("error: " + ex.Message);
            return ExitUsage;
        }
    }

    private async Task<int> RunCoreAsync(BenchmarkOptions options, CancellationToken ct)
    {
        if (options.Help)
        {
            _out.WriteLine(BenchmarkOptions.Usage);
            return ExitOk;
        }

        var tasks = SelectTasks(options);
        if (options.List)
        {
            foreach (var task in tasks)
            {
                Print($"{task.Id,-22} {task.Toolchain,-7} {task.Title}");
            }
            return ExitOk;
        }

        var mode = options.Mode!.Value;
        var target = mode == BenchmarkMode.Live ? CreateLiveTarget(options) : ModelTarget.Scripted();
        _sanitizer.AddSecret(target.ApiKey);

        if (mode == BenchmarkMode.Live)
        {
            foreach (var line in LiveRunEstimate.For(tasks, target).Describe(target))
            {
                Print(line);
            }
            if (!options.AllowAgentCode)
            {
                Print("Nothing was run. A live run executes code written by the model (its own test runs and the hidden " +
                      "verification). If you accept that, re-run with --allow-agent-code (and --yes).");
                return ExitUsage;
            }
            if (!options.Yes)
            {
                Print("Nothing was run. Re-run with --yes to start the live benchmark.");
                return ExitUsage;
            }
        }

        // Read before anything is written: --compare may point into the output directory.
        var previous = options.ComparePath is null ? null : ResultsJson.Load(options.ComparePath);
        var outputDirectory = Path.GetFullPath(options.OutputDirectory);
        Directory.CreateDirectory(outputDirectory);

        var settings = new BenchmarkRunSettings
        {
            Mode = mode,
            Tasks = tasks,
            Target = target,
            // Scripted mode only runs the repository's own prepared files; live mode needs the explicit flag.
            AllowAgentCode = mode == BenchmarkMode.Scripted || options.AllowAgentCode,
            Language = options.Language,
            Sanitizer = _sanitizer,
            KeepWorkspacesDirectory = options.KeepWorkspaces ? Path.Combine(outputDirectory, "workspaces") : null,
            Log = line => _out.WriteLine(line)
        };
        settings = ConfigureSettings?.Invoke(settings) ?? settings;

        Print($"Running {tasks.Count} task(s) in {(mode == BenchmarkMode.Live ? "live" : "scripted")} mode...");
        // Secrets are redacted on the values themselves, before JSON or Markdown escaping changes their spelling.
        var results = ResultsSanitizer.Apply(await new BenchmarkRunner(settings).RunAsync(ct), _sanitizer);

        var comparison = previous is null ? null : ResultsComparison.Build(previous, results);
        // Last line of defence: whatever reached the report text, a key never leaves the process in it.
        File.WriteAllText(Path.Combine(outputDirectory, ResultsJson.FileName), _sanitizer.Sanitize(ResultsJson.Serialize(results)));
        File.WriteAllText(Path.Combine(outputDirectory, MarkdownReportWriter.FileName), _sanitizer.Sanitize(MarkdownReportWriter.Write(results, comparison)));

        var totals = results.Totals;
        Print($"Done: {totals.Passed} passed, {totals.Failed} failed, {totals.Skipped} skipped.");
        if (comparison is not null)
        {
            _out.WriteLine();
            Print(comparison);
        }
        _out.WriteLine($"Report: {Path.Combine(options.OutputDirectory, MarkdownReportWriter.FileName)}");
        _out.WriteLine($"Results: {Path.Combine(options.OutputDirectory, ResultsJson.FileName)}");

        if (mode == BenchmarkMode.Scripted && results.Tasks.Any(t => t.ExpectationMet == false))
        {
            Print("Scripted mode: at least one scenario did not end the way its script expects. See the report.");
            return ExitUnexpectedOutcome;
        }
        return ExitOk;
    }

    private static List<BenchmarkTask> SelectTasks(BenchmarkOptions options)
    {
        var all = BenchmarkTaskLoader.LoadAll(options.TasksDirectory ?? BenchmarkTaskLoader.DefaultSuiteDirectory);
        if (options.TaskIds.Count == 0)
        {
            return all.ToList();
        }

        var known = all.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        if (options.TaskIds.Any(id => !known.Contains(id)))
        {
            throw new BenchmarkUsageException("Unknown task id. Known tasks: " + string.Join(", ", all.Select(t => t.Id)));
        }
        return all.Where(t => options.TaskIds.Contains(t.Id)).ToList();
    }

    private ModelTarget CreateLiveTarget(BenchmarkOptions options)
    {
        var config = options.ConfigPath is not null
            ? LiveProviderConfigLoader.FromFile(options.ConfigPath)
            : LiveProviderConfigLoader.FromEnvironment(_getVariable);
        var target = LiveProviderConfigLoader.CreateTarget(config, _getVariable);
        if (!string.IsNullOrWhiteSpace(config.ApiKeyEnv))
        {
            _removeVariable?.Invoke(config.ApiKeyEnv.Trim());
        }
        return target;
    }

    private void Print(string text) => _out.WriteLine(_sanitizer.Sanitize(text));

    /// <summary>
    /// Process-wide precautions of the executable (not used by in-process tests): the data directory variable
    /// points into a temp directory, so no code path can fall back to the user's data directory, and
    /// secret-looking variables are dropped from the environment the agent's commands inherit.
    /// </summary>
    public static void HardenProcess()
    {
        var fallback = Path.Combine(Path.GetFullPath(Path.GetTempPath()), BenchmarkRunRoot.DirectoryPrefix + "unused-" + Guid.NewGuid().ToString("N")[..8]);
        Environment.SetEnvironmentVariable(AppDataPaths.EnvironmentVariable, fallback);
        ProcessEnvironmentScrubber.Scrub();
    }
}
