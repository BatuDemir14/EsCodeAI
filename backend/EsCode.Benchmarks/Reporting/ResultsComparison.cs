using System.Globalization;
using System.Text;

namespace EsCode.Benchmarks.Reporting;

/// <summary>The difference between a run and an earlier <c>results.json</c>, as a Markdown section.</summary>
public static class ResultsComparison
{
    public static string Build(BenchmarkResults previous, BenchmarkResults current)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("## Comparison with the previous run\n\n");
        sb.Append(inv, $"- Previous: {previous.StartedAtUtc:yyyy-MM-dd HH:mm:ss} UTC, commit {E(previous.RunnerCommit)}, {E(previous.Mode)} mode, model {E(previous.ModelId)}\n");
        sb.Append(inv, $"- Current: {current.StartedAtUtc:yyyy-MM-dd HH:mm:ss} UTC, commit {E(current.RunnerCommit)}, {E(current.Mode)} mode, model {E(current.ModelId)}\n");
        if (previous.Mode != current.Mode || previous.ModelId != current.ModelId || previous.PromptLanguage != current.PromptLanguage)
        {
            sb.Append("- Note: mode, model or prompt language differ between the two runs; the deltas compare different things.\n");
        }
        sb.Append('\n');

        var before = previous.Totals;
        var after = current.Totals;
        sb.Append(inv, $"Totals: passed {before.Passed} -> {after.Passed} ({Signed(after.Passed - before.Passed)}), ");
        sb.Append(inv, $"failed {before.Failed} -> {after.Failed} ({Signed(after.Failed - before.Failed)}), ");
        sb.Append(inv, $"round-trips {Signed(after.ModelRoundTrips - before.ModelRoundTrips)}, ");
        sb.Append(inv, $"tool calls {Signed(after.ToolCalls - before.ToolCalls)}, ");
        sb.Append(inv, $"tokens {Signed(after.Tokens.Total - before.Tokens.Total)}, ");
        sb.Append(inv, $"cost {CostDelta(before.EstimatedCostUsd, after.EstimatedCostUsd)}, ");
        sb.Append(inv, $"duration {SecondsDelta(after.DurationMs - before.DurationMs)}\n\n");

        sb.Append("| Task | Previous | Current | Change | Round-trips | Tool calls | Tokens | Cost (USD) | Time (s) |\n");
        sb.Append("|---|---|---|---|---:|---:|---:|---:|---:|\n");

        var old = previous.Tasks.ToDictionary(t => t.Key, StringComparer.Ordinal);
        foreach (var task in current.Tasks)
        {
            if (!old.TryGetValue(task.Key, out var prior))
            {
                sb.Append(inv, $"| {E(task.Key)} | (not run) | {Verdict(task)} | new | {task.ModelRoundTrips} | {task.ToolCalls} | {task.Tokens.Total} | {MarkdownReportWriter.Cost(task.EstimatedCostUsd)} | {MarkdownReportWriter.Seconds(task.DurationMs)} |\n");
                continue;
            }

            sb.Append(inv, $"| {E(task.Key)} | {Verdict(prior)} | {Verdict(task)} | {Change(prior, task)} | {Signed(task.ModelRoundTrips - prior.ModelRoundTrips)} | {Signed(task.ToolCalls - prior.ToolCalls)} | {Signed(task.Tokens.Total - prior.Tokens.Total)} | {CostDelta(prior.EstimatedCostUsd, task.EstimatedCostUsd)} | {SecondsDelta(task.DurationMs - prior.DurationMs)} |\n");
        }

        var currentKeys = current.Tasks.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in previous.Tasks.Where(t => !currentKeys.Contains(t.Key)))
        {
            sb.Append(inv, $"| {E(gone.Key)} | {Verdict(gone)} | (not run) | removed | | | | | |\n");
        }

        return sb.ToString();
    }

    /// <summary>Number of tasks that passed in the previous run and do not pass now.</summary>
    public static int Regressions(BenchmarkResults previous, BenchmarkResults current)
    {
        var old = previous.Tasks.ToDictionary(t => t.Key, StringComparer.Ordinal);
        return current.Tasks.Count(t => old.TryGetValue(t.Key, out var prior) && prior.Success && t.Outcome == TaskResult.OutcomeFailed);
    }

    /// <summary>The previous results file is input like any other: its text is escaped too.</summary>
    private static string E(string? text) => MarkdownEscaper.Inline(text);

    private static string Verdict(TaskResult task) =>
        E(task.FailureCategory is null ? task.Outcome : $"{task.Outcome} ({task.FailureCategory})");

    private static string Change(TaskResult before, TaskResult after)
    {
        if (before.Success && after.Outcome == TaskResult.OutcomeFailed) return "**regressed**";
        if (!before.Success && after.Success) return "fixed";
        return before.OutcomeKey == after.OutcomeKey ? "same" : "changed";
    }

    private static string Signed(long delta) => delta > 0 ? "+" + delta.ToString(CultureInfo.InvariantCulture) : delta.ToString(CultureInfo.InvariantCulture);

    private static string CostDelta(decimal? before, decimal? after)
    {
        if (!before.HasValue || !after.HasValue) return "—";
        var delta = after.Value - before.Value;
        return (delta > 0 ? "+" : string.Empty) + delta.ToString("0.0000", CultureInfo.InvariantCulture);
    }

    private static string SecondsDelta(long deltaMs) =>
        (deltaMs > 0 ? "+" : string.Empty) + (deltaMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture);
}
