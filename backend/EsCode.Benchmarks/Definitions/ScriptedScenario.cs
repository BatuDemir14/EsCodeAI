namespace EsCode.Benchmarks.Definitions;

/// <summary>
/// A scripted model run of one task. <c>solve</c> is the script that solves the task; the others are
/// deliberately bad (wrong solution, loop, forbidden command) and state the outcome the runner has to detect.
/// </summary>
public sealed record ScriptedScenario
{
    public const string SolveName = "solve";

    public required string Name { get; init; }

    public string? Description { get; init; }

    /// <summary>Accepted outcomes: <c>success</c> or failure categories (see <c>FailureCategories</c>).</summary>
    public IReadOnlyList<string> Expect { get; init; } = ["success"];

    public BenchmarkLimitOverrides? Limits { get; init; }

    public IReadOnlyList<ScriptedStep> Steps { get; init; } = [];
}
