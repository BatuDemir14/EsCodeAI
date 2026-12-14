using System.Diagnostics;
using EsCode.Benchmarks;
using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Running;

namespace EsCode.Tests.Benchmarks;

/// <summary>
/// One scripted benchmark run through the command-line entry (in process), shared by the tests that inspect
/// its reports. Hooks watch the workspace and the model requests while the agent runs.
/// </summary>
public sealed class ScriptedRunFixture : IDisposable
{
    public const string Canary = "ESCODE-BENCH-HIDDEN-VERIFY";

    private readonly object _gate = new();

    public ScriptedRunFixture()
    {
        OutputDirectory = Path.Combine(Path.GetTempPath(), "escode-bench-test-out-" + Guid.NewGuid().ToString("N")[..8]);
        var console = new StringWriter();
        var cli = new BenchmarkCli(console, _ => null)
        {
            ConfigureSettings = settings => settings with
            {
                Hooks = new BenchmarkRunHooks
                {
                    OnAgentEvent = (context, _) => CheckNoHiddenFiles(context, "while the agent ran"),
                    OnAgentFinished = context =>
                    {
                        CheckNoHiddenFiles(context, "when the agent finished");
                        CheckModelNeverSawHiddenFiles(context);
                    },
                    BeforeCleanup = context =>
                    {
                        lock (_gate)
                        {
                            Sandboxes.Add(context.Sandbox);
                            DataDirectoriesHadDatabase.Add(File.Exists(context.Sandbox.DatabasePath));
                        }
                    }
                }
            }
        };

        var clock = Stopwatch.StartNew();
        ExitCode = cli.RunAsync(["--mode", "scripted", "--out", OutputDirectory, "--keep-workspaces"]).GetAwaiter().GetResult();
        clock.Stop();
        Elapsed = clock.Elapsed;
        ConsoleText = console.ToString();

        var resultsPath = Path.Combine(OutputDirectory, ResultsJson.FileName);
        ResultsText = File.Exists(resultsPath) ? File.ReadAllText(resultsPath) : string.Empty;
        var reportPath = Path.Combine(OutputDirectory, MarkdownReportWriter.FileName);
        ReportText = File.Exists(reportPath) ? File.ReadAllText(reportPath) : string.Empty;
        Results = ResultsText.Length > 0 ? ResultsJson.Parse(ResultsText) : null;
    }

    public string OutputDirectory { get; }
    public int ExitCode { get; }
    public TimeSpan Elapsed { get; }
    public string ConsoleText { get; }
    public string ResultsText { get; }
    public string ReportText { get; }
    public BenchmarkResults? Results { get; }

    /// <summary>Hidden-verification leaks seen by the hooks; must stay empty.</summary>
    public List<string> Leaks { get; } = new();

    public List<BenchmarkSandbox> Sandboxes { get; } = new();
    public List<bool> DataDirectoriesHadDatabase { get; } = new();
    public int ModelRequestsChecked { get; private set; }

    public TaskResult Task(string key) =>
        Results!.Tasks.Single(t => t.Key == key);

    private void CheckNoHiddenFiles(TaskRunContext context, string when)
    {
        var workspace = context.Sandbox.Workspace;
        var hiddenNames = Directory.EnumerateFiles(context.Task.VerifyDirectory).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();

        if (Directory.Exists(Path.Combine(workspace, VerificationSpec.HiddenDirectoryName)))
        {
            problems.Add($"{context.Task.Id}: {VerificationSpec.HiddenDirectoryName} existed {when}");
        }
        foreach (var file in Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories))
        {
            if (hiddenNames.Contains(Path.GetFileName(file)))
            {
                problems.Add($"{context.Task.Id}: hidden file {Path.GetFileName(file)} was in the workspace {when}");
            }
        }

        if (problems.Count > 0)
        {
            lock (_gate)
            {
                Leaks.AddRange(problems);
            }
        }
    }

    private void CheckModelNeverSawHiddenFiles(TaskRunContext context)
    {
        var requests = context.ScriptedClient?.RequestTexts ?? [];
        var hiddenNames = Directory.EnumerateFiles(context.Task.VerifyDirectory).Select(f => Path.GetFileName(f)!).ToList();
        lock (_gate)
        {
            ModelRequestsChecked += requests.Count;
            foreach (var request in requests)
            {
                if (request.Contains(Canary, StringComparison.Ordinal) ||
                    request.Contains(VerificationSpec.HiddenDirectoryName, StringComparison.Ordinal) ||
                    hiddenNames.Any(name => request.Contains(name, StringComparison.OrdinalIgnoreCase)))
                {
                    Leaks.Add($"{context.Task.Id}: a model request mentioned the hidden verification");
                }
            }
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(OutputDirectory)) Directory.Delete(OutputDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Temp output; the OS cleans it up.
        }
    }
}
