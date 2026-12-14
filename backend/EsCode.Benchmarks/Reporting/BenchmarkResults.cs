namespace EsCode.Benchmarks.Reporting;

/// <summary>
/// The content of <c>results.json</c>. The schema is versioned; fields are only added within a version.
/// It holds nothing that identifies the machine or the user: no user name, home path, host name, base URL
/// or key.
/// </summary>
public sealed record BenchmarkResults
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary><c>scripted</c> or <c>live</c>.</summary>
    public required string Mode { get; init; }

    /// <summary>Short commit of the runner's source tree, or <c>unknown</c>.</summary>
    public string RunnerCommit { get; init; } = "unknown";

    public required string ModelId { get; init; }

    /// <summary><c>scripted</c>, <c>openai-compatible</c> or <c>anthropic</c>.</summary>
    public required string ProviderType { get; init; }

    public DateTime StartedAtUtc { get; init; }

    public string PromptLanguage { get; init; } = Definitions.BenchmarkTask.DefaultLanguage;

    /// <summary><c>windows</c>, <c>linux</c> or <c>macos</c>.</summary>
    public string Platform { get; init; } = string.Empty;

    /// <summary>Version of each toolchain that was found, by toolchain name.</summary>
    public IReadOnlyDictionary<string, string> Toolchains { get; init; } = new Dictionary<string, string>();

    public ResultsTotals Totals { get; init; } = new();

    public IReadOnlyList<TaskResult> Tasks { get; init; } = [];
}
