using System.Text.Json.Serialization;

namespace EsCode.Benchmarks.Reporting;

/// <summary>The record of one task run in <c>results.json</c>.</summary>
public sealed record TaskResult
{
    public const string OutcomePassed = "passed";
    public const string OutcomeFailed = "failed";
    public const string OutcomeSkipped = "skipped";

    public required string Id { get; init; }

    /// <summary>Scripted mode: the scenario that was replayed; null in live mode.</summary>
    public string? Scenario { get; init; }

    public string Title { get; init; } = string.Empty;
    public string Toolchain { get; init; } = string.Empty;

    /// <summary><c>passed</c>, <c>failed</c> or <c>skipped</c>.</summary>
    public required string Outcome { get; init; }

    /// <summary>True when the hidden verification passed.</summary>
    public bool Success { get; init; }

    /// <summary>One of <see cref="FailureCategories"/>; null when the task passed.</summary>
    public string? FailureCategory { get; init; }

    /// <summary>How the agent's last turn ended (see <c>StopReasons</c>); null when the task was skipped.</summary>
    public string? StopReason { get; init; }

    /// <summary>The benchmark cap that ended the run, if any.</summary>
    public string? CapHit { get; init; }

    /// <summary>Scripted mode: the outcomes the scenario accepts.</summary>
    public IReadOnlyList<string>? Expected { get; init; }

    /// <summary>Scripted mode: whether the outcome is one of <see cref="Expected"/>.</summary>
    public bool? ExpectationMet { get; init; }

    public int Turns { get; init; }
    public int ModelRoundTrips { get; init; }
    public int ToolCalls { get; init; }
    public IReadOnlyDictionary<string, int> ToolCallsByTool { get; init; } = new Dictionary<string, int>();
    public int FailedToolCalls { get; init; }
    public int ApprovalsRequested { get; init; }
    public int ApprovalsDenied { get; init; }
    public TokenUsage Tokens { get; init; } = TokenUsage.Zero;

    /// <summary>Estimated USD cost; null when the model's price is unknown.</summary>
    public decimal? EstimatedCostUsd { get; init; }

    public long DurationMs { get; init; }
    public long AgentDurationMs { get; init; }
    public long VerificationDurationMs { get; init; }
    public int FilesChanged { get; init; }
    public IReadOnlyList<string> ChangedFiles { get; init; } = [];
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Identifies the record across runs: the task id, plus the scenario for the deliberately bad scripts.</summary>
    [JsonIgnore]
    public string Key => Scenario is null or Definitions.ScriptedScenario.SolveName ? Id : $"{Id}#{Scenario}";

    /// <summary><c>success</c> or the failure category: what scripted scenarios compare with <c>expect</c>.</summary>
    [JsonIgnore]
    public string OutcomeKey => Success ? FailureCategories.Success : FailureCategory ?? FailureCategories.Other;
}
