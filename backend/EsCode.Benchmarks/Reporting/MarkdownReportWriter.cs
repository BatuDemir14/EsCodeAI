using System.Globalization;
using System.Text;

namespace EsCode.Benchmarks.Reporting;

/// <summary>
/// Renders <c>report.md</c>: header, summary, one table row per task and notes for the tasks that have any.
/// Every value that can come from the model or from agent-written code goes through
/// <see cref="MarkdownEscaper"/>; secrets are redacted before that (see <see cref="ResultsSanitizer"/>).
/// </summary>
public static class MarkdownReportWriter
{
    public const string FileName = "report.md";

    public const string ScriptedDisclaimer =
        "Scripted mode replays prepared model scripts through the real agent loop. It validates the benchmark " +
        "runner itself (isolation, caps, approval policy, hidden verification, reporting). " +
        "It does NOT measure the quality of any model.";

    private const string Unknown = "—";

    public static string Write(BenchmarkResults results, string? comparisonMarkdown = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        bool scripted = results.Mode == "scripted";

        sb.Append("# EsCode agent benchmark: ").Append(E(results.Mode)).Append(" mode\n\n");
        if (scripted)
        {
            sb.Append("> ").Append(ScriptedDisclaimer).Append("\n\n");
        }

        sb.Append("- Date (UTC): ").Append(results.StartedAtUtc.ToString("yyyy-MM-dd HH:mm:ss", inv)).Append('\n');
        sb.Append("- Runner commit: ").Append(E(results.RunnerCommit)).Append('\n');
        sb.Append("- Model: ").Append(E(results.ModelId)).Append(" (").Append(E(results.ProviderType)).Append(")\n");
        sb.Append("- Prompt language: ").Append(E(results.PromptLanguage)).Append('\n');
        sb.Append("- Platform: ").Append(E(results.Platform));
        if (results.Toolchains.Count > 0)
        {
            sb.Append("; toolchains: ")
              .Append(string.Join(", ", results.Toolchains.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => E($"{t.Key} {t.Value}"))));
        }
        sb.Append('\n');
        sb.Append("- Results schema version: ").Append(results.SchemaVersion.ToString(inv)).Append("\n\n");

        var totals = results.Totals;
        sb.Append("## Summary\n\n");
        sb.Append("| Tasks | Passed | Failed | Skipped | Success rate | Round-trips | Tool calls | Denied commands | Tokens (prompt / completion) | Cache (read / write) | Est. cost (USD) | Duration (s) |\n");
        sb.Append("|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|\n");
        sb.Append(inv, $"| {totals.Tasks} | {totals.Passed} | {totals.Failed} | {totals.Skipped} | {Percent(totals.SuccessRate)} | {totals.ModelRoundTrips} | {totals.ToolCalls} | {totals.ApprovalsDenied} | {totals.Tokens.Prompt} / {totals.Tokens.Completion} | {totals.Tokens.CacheRead} / {totals.Tokens.CacheCreation} | {Cost(totals.EstimatedCostUsd)} | {Seconds(totals.DurationMs)} |\n\n");

        if (scripted)
        {
            int judged = results.Tasks.Count(t => t.ExpectationMet.HasValue);
            int met = results.Tasks.Count(t => t.ExpectationMet == true);
            sb.Append(inv, $"Scripted expectations met: {met} of {judged}. ");
            sb.Append("Failed rows below are deliberate: those scripts deliver a wrong solution, loop, or ask for a forbidden command, and the runner has to detect it.\n\n");
        }

        sb.Append("## Tasks\n\n");
        sb.Append("| Task | Result | Category | Stop reason | Turns | Round-trips | Tool calls | Denied | Prompt tok. | Completion tok. | Cost (USD) | Time (s) | Files changed |");
        sb.Append(scripted ? " Expected |\n" : "\n");
        sb.Append("|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        sb.Append(scripted ? "---|\n" : "\n");
        foreach (var task in results.Tasks)
        {
            sb.Append(inv, $"| {E(task.Key)} | {E(task.Outcome)} | {E(task.FailureCategory ?? Unknown)} | {E(task.StopReason ?? Unknown)} | {task.Turns} | {task.ModelRoundTrips} | {task.ToolCalls} | {task.ApprovalsDenied} | {task.Tokens.Prompt} | {task.Tokens.Completion} | {Cost(task.EstimatedCostUsd)} | {Seconds(task.DurationMs)} | {task.FilesChanged} |");
            if (scripted)
            {
                sb.Append(' ').Append(Expectation(task)).Append(" |");
            }
            sb.Append('\n');
        }
        sb.Append("\n— in a cost column means the model's price is unknown; nothing is guessed.\n\n");

        sb.Append("## Notes\n\n");
        foreach (var task in results.Tasks)
        {
            sb.Append("### ").Append(E(task.Key)).Append(": ").Append(E(task.Outcome));
            if (task.FailureCategory is not null)
            {
                sb.Append(" (").Append(E(task.FailureCategory)).Append(')');
            }
            sb.Append("\n\n");
            sb.Append("- ").Append(E(task.Title)).Append(" (").Append(E(task.Toolchain)).Append(")\n");
            if (task.ToolCallsByTool.Count > 0)
            {
                sb.Append("- Tool calls: ")
                  .Append(string.Join(", ", task.ToolCallsByTool.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => $"{MarkdownEscaper.CodeSpan(t.Key)} x{t.Value.ToString(inv)}")));
                if (task.FailedToolCalls > 0)
                {
                    sb.Append(inv, $" ({task.FailedToolCalls} failed)");
                }
                sb.Append('\n');
            }
            if (task.ApprovalsRequested > 0)
            {
                sb.Append(inv, $"- Command approvals: {task.ApprovalsRequested} requested, {task.ApprovalsDenied} denied\n");
            }
            if (task.ChangedFiles.Count > 0)
            {
                sb.Append("- Files changed: ").Append(string.Join(", ", task.ChangedFiles.Select(MarkdownEscaper.CodeSpan))).Append('\n');
            }
            if (task.Notes.Count > 0)
            {
                // Notes carry model and tool output: always fenced, never interpreted as Markdown.
                sb.Append("- Notes:\n\n").Append(MarkdownEscaper.FencedBlock(string.Join("\n", task.Notes)));
            }
            sb.Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(comparisonMarkdown))
        {
            sb.Append(comparisonMarkdown.TrimEnd()).Append('\n');
        }

        return sb.ToString();
    }

    private static string Expectation(TaskResult task) => task.ExpectationMet switch
    {
        true => E(string.Join(" / ", task.Expected ?? [])) + " (met)",
        false => E(string.Join(" / ", task.Expected ?? [])) + " (**NOT met**)",
        null => Unknown
    };

    internal static string Cost(decimal? cost) => cost.HasValue ? cost.Value.ToString("0.0000", CultureInfo.InvariantCulture) : Unknown;

    internal static string Seconds(long milliseconds) => (milliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture);

    private static string Percent(double? rate) => rate.HasValue ? (rate.Value * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%" : Unknown;

    private static string E(string? text) => MarkdownEscaper.Inline(text);
}
