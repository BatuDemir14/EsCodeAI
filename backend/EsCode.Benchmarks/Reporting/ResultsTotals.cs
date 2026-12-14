namespace EsCode.Benchmarks.Reporting;

/// <summary>Sums over all task records of a run.</summary>
public sealed record ResultsTotals
{
    public int Tasks { get; init; }
    public int Passed { get; init; }
    public int Failed { get; init; }
    public int Skipped { get; init; }

    /// <summary>Passed divided by tasks that ran (skipped ones excluded); null when nothing ran.</summary>
    public double? SuccessRate { get; init; }

    public int Turns { get; init; }
    public int ModelRoundTrips { get; init; }
    public int ToolCalls { get; init; }
    public int ApprovalsDenied { get; init; }
    public TokenUsage Tokens { get; init; } = TokenUsage.Zero;

    /// <summary>Sum of the known costs; null when no task has a known price.</summary>
    public decimal? EstimatedCostUsd { get; init; }

    public long DurationMs { get; init; }

    public static ResultsTotals From(IReadOnlyList<TaskResult> tasks)
    {
        int passed = tasks.Count(t => t.Outcome == TaskResult.OutcomePassed);
        int skipped = tasks.Count(t => t.Outcome == TaskResult.OutcomeSkipped);
        int ran = tasks.Count - skipped;
        var costs = tasks.Where(t => t.EstimatedCostUsd.HasValue).Select(t => t.EstimatedCostUsd!.Value).ToList();
        return new ResultsTotals
        {
            Tasks = tasks.Count,
            Passed = passed,
            Failed = ran - passed,
            Skipped = skipped,
            SuccessRate = ran == 0 ? null : Math.Round((double)passed / ran, 4),
            Turns = tasks.Sum(t => t.Turns),
            ModelRoundTrips = tasks.Sum(t => t.ModelRoundTrips),
            ToolCalls = tasks.Sum(t => t.ToolCalls),
            ApprovalsDenied = tasks.Sum(t => t.ApprovalsDenied),
            Tokens = new TokenUsage(
                tasks.Sum(t => t.Tokens.Prompt),
                tasks.Sum(t => t.Tokens.Completion),
                tasks.Sum(t => t.Tokens.CacheRead),
                tasks.Sum(t => t.Tokens.CacheCreation)),
            EstimatedCostUsd = costs.Count == 0 ? null : costs.Sum(),
            DurationMs = tasks.Sum(t => t.DurationMs)
        };
    }
}
