namespace EsCode.Benchmarks.Reporting;

/// <summary>
/// Applies the <see cref="ReportSanitizer"/> (secret redaction, machine paths) to every text field of a
/// result set. It runs on the values themselves, before they are serialized to JSON or escaped for
/// Markdown, because both change how a secret would be spelled.
/// </summary>
public static class ResultsSanitizer
{
    public static BenchmarkResults Apply(BenchmarkResults results, ReportSanitizer sanitizer)
    {
        string Clean(string? text) => sanitizer.Sanitize(text);
        string? CleanOrNull(string? text) => text is null ? null : sanitizer.Sanitize(text);

        return results with
        {
            Mode = Clean(results.Mode),
            RunnerCommit = Clean(results.RunnerCommit),
            ModelId = Clean(results.ModelId),
            ProviderType = Clean(results.ProviderType),
            PromptLanguage = Clean(results.PromptLanguage),
            Platform = Clean(results.Platform),
            Toolchains = results.Toolchains.ToDictionary(t => Clean(t.Key), t => Clean(t.Value)),
            Tasks = results.Tasks.Select(task => task with
            {
                Id = Clean(task.Id),
                Scenario = CleanOrNull(task.Scenario),
                Title = Clean(task.Title),
                Toolchain = Clean(task.Toolchain),
                Outcome = Clean(task.Outcome),
                FailureCategory = CleanOrNull(task.FailureCategory),
                StopReason = CleanOrNull(task.StopReason),
                CapHit = CleanOrNull(task.CapHit),
                Expected = task.Expected?.Select(Clean).ToList(),
                ToolCallsByTool = Merge(task.ToolCallsByTool, Clean),
                ChangedFiles = task.ChangedFiles.Select(Clean).ToList(),
                Notes = task.Notes.Select(Clean).ToList()
            }).ToList()
        };
    }

    /// <summary>Tool names come from the model; two names may collapse into one once a secret is redacted.</summary>
    private static Dictionary<string, int> Merge(IReadOnlyDictionary<string, int> counts, Func<string?, string> clean)
    {
        var merged = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, count) in counts)
        {
            var key = clean(name);
            merged[key] = merged.GetValueOrDefault(key) + count;
        }
        return merged;
    }
}
