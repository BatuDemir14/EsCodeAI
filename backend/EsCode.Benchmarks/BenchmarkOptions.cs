using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Running;

namespace EsCode.Benchmarks;

/// <summary>The command line of the benchmark runner.</summary>
public sealed record BenchmarkOptions
{
    public const string DefaultOutputDirectory = "benchmark-results";

    public const string Usage = """
        EsCode agent benchmark

        Usage:
          dotnet run --project backend/EsCode.Benchmarks -- --mode scripted|live [options]

        Options:
          --mode scripted|live   scripted: prepared model scripts, no provider, runs on CI (validates the runner).
                                 live: your own provider and model (needs --yes).
          --task <id>            Run only this task; may be repeated. Default: all tasks.
          --out <dir>            Where results.json and report.md are written. Default: ./benchmark-results
          --compare <file>       A previous results.json; prints the deltas and adds them to report.md.
          --lang en|tr           Language of the task prompts. Default: en
          --config <file>        Live mode: provider config file (otherwise ESCODE_BENCH_* variables are used).
          --yes                  Live mode: confirm the run after the token/cost ceiling was shown.
          --allow-agent-code     Live mode: allow code written by the model to be executed (its own test runs
                                 and the hidden verification). It runs UNSANDBOXED, as your user. Required.
          --keep-workspaces      Copy each task's final workspace to <out>/workspaces.
          --tasks-dir <dir>      Use another task set instead of the built-in one.
          --list                 List the tasks and exit.
          --help                 Show this text.

        Live mode provider (environment variables; in a --config JSON file the properties are providerType,
        baseUrl, modelId, apiKeyEnv, inputPricePerMTok, outputPricePerMTok, contextWindow, maxOutputTokens):
          ESCODE_BENCH_PROVIDER      openai (any OpenAI-compatible endpoint) | anthropic
          ESCODE_BENCH_BASE_URL      e.g. https://api.openai.com/v1 or http://127.0.0.1:1234/v1
          ESCODE_BENCH_MODEL         model id
          ESCODE_BENCH_API_KEY_ENV   NAME of the environment variable that holds the API key (never the key itself)
          ESCODE_BENCH_INPUT_PRICE_PER_MTOK / ESCODE_BENCH_OUTPUT_PRICE_PER_MTOK   optional, USD per million tokens
          ESCODE_BENCH_CONTEXT_WINDOW / ESCODE_BENCH_MAX_OUTPUT_TOKENS             optional
        """;

    public BenchmarkMode? Mode { get; init; }
    public IReadOnlyList<string> TaskIds { get; init; } = [];
    public string OutputDirectory { get; init; } = DefaultOutputDirectory;
    public string? ComparePath { get; init; }
    public string Language { get; init; } = BenchmarkTask.DefaultLanguage;
    public string? ConfigPath { get; init; }
    public bool Yes { get; init; }
    public bool AllowAgentCode { get; init; }
    public bool KeepWorkspaces { get; init; }
    public string? TasksDirectory { get; init; }
    public bool List { get; init; }
    public bool Help { get; init; }

    /// <exception cref="BenchmarkUsageException">Unknown option, missing value or missing mode.</exception>
    public static BenchmarkOptions Parse(IReadOnlyList<string> args)
    {
        var options = new BenchmarkOptions();
        var taskIds = new List<string>();

        for (int i = 0; i < args.Count; i++)
        {
            string Value() => i + 1 < args.Count
                ? args[++i]
                : throw new BenchmarkUsageException($"Option {args[i]} needs a value.");

            switch (args[i])
            {
                case "--mode":
                    options = options with
                    {
                        Mode = Value().ToLowerInvariant() switch
                        {
                            "scripted" => BenchmarkMode.Scripted,
                            "live" => BenchmarkMode.Live,
                            _ => throw new BenchmarkUsageException("--mode must be 'scripted' or 'live'.")
                        }
                    };
                    break;
                case "--task":
                    taskIds.Add(Value());
                    break;
                case "--out":
                    options = options with { OutputDirectory = Value() };
                    break;
                case "--compare":
                    options = options with { ComparePath = Value() };
                    break;
                case "--lang":
                    var language = Value().ToLowerInvariant();
                    if (language is not ("en" or "tr"))
                    {
                        throw new BenchmarkUsageException("--lang must be 'en' or 'tr'.");
                    }
                    options = options with { Language = language };
                    break;
                case "--config":
                    options = options with { ConfigPath = Value() };
                    break;
                case "--tasks-dir":
                    options = options with { TasksDirectory = Value() };
                    break;
                case "--yes":
                    options = options with { Yes = true };
                    break;
                case "--allow-agent-code":
                    options = options with { AllowAgentCode = true };
                    break;
                case "--keep-workspaces":
                    options = options with { KeepWorkspaces = true };
                    break;
                case "--list":
                    options = options with { List = true };
                    break;
                case "--help" or "-h":
                    options = options with { Help = true };
                    break;
                default:
                    // Never echo the argument: a key pasted on the command line must not end up in a log.
                    throw new BenchmarkUsageException("Unknown option. Run with --help for the list of options.");
            }
        }

        options = options with { TaskIds = taskIds };
        if (!options.Help && !options.List && options.Mode is null)
        {
            throw new BenchmarkUsageException("--mode scripted|live is required. Run with --help for the list of options.");
        }
        if (string.IsNullOrWhiteSpace(options.OutputDirectory))
        {
            throw new BenchmarkUsageException("--out needs a directory.");
        }
        return options;
    }
}
