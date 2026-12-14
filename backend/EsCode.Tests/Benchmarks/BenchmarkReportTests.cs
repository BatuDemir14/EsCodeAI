using EsCode.Benchmarks;
using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Running;

namespace EsCode.Tests.Benchmarks;

/// <summary>results.json, report.md (with untrusted text escaped), the comparison and the command line.</summary>
public sealed class BenchmarkReportTests
{
    private const string Hostile =
        "<script>alert(1)</script> ![pixel](https://evil.invalid/p.png) [click](https://evil.invalid) | cell | `tick` ```` four\nsecond line </details> | x |";

    private static TaskResult Task(string id, bool success, string? category = null, int roundTrips = 3, long tokens = 1000, decimal? cost = null) => new()
    {
        Id = id,
        Title = "Title of " + id,
        Toolchain = "node",
        Outcome = success ? TaskResult.OutcomePassed : TaskResult.OutcomeFailed,
        Success = success,
        FailureCategory = category,
        StopReason = StopReasons.Completed,
        Turns = 1,
        ModelRoundTrips = roundTrips,
        ToolCalls = 2,
        ToolCallsByTool = new Dictionary<string, int> { ["write_file"] = 2 },
        Tokens = new TokenUsage(tokens, 100, 10, 5),
        EstimatedCostUsd = cost,
        DurationMs = 1500
    };

    private static BenchmarkResults Results(params TaskResult[] tasks) => new()
    {
        Mode = "live",
        ModelId = "model-x",
        ProviderType = "openai-compatible",
        RunnerCommit = "abcdef1234",
        StartedAtUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        Platform = "linux",
        Toolchains = new Dictionary<string, string> { ["node"] = "22.1.0" },
        Totals = ResultsTotals.From(tasks),
        Tasks = tasks
    };

    [Fact]
    public void ResultsJson_RoundTrips_WithAStableVersionedSchema()
    {
        var results = Results(Task("a-task", true, cost: 0.0123m), Task("b-task", false, FailureCategories.CapHit));
        var json = ResultsJson.Serialize(results);

        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);
        foreach (var field in new[]
                 {
                     "mode", "runnerCommit", "modelId", "providerType", "startedAtUtc", "totals", "tasks", "success",
                     "failureCategory", "stopReason", "capHit", "turns", "modelRoundTrips", "toolCalls", "toolCallsByTool",
                     "approvalsDenied", "tokens", "prompt", "completion", "cacheRead", "cacheCreation", "estimatedCostUsd",
                     "durationMs", "filesChanged", "notes"
                 })
        {
            Assert.Contains($"\"{field}\":", json, StringComparison.Ordinal);
        }
        Assert.Contains("\"estimatedCostUsd\": null", json, StringComparison.Ordinal);

        var parsed = ResultsJson.Parse(json);
        Assert.Equal(results.Tasks.Select(t => t.Key), parsed.Tasks.Select(t => t.Key));
        Assert.Equal(0.0123m, parsed.Tasks[0].EstimatedCostUsd);
        Assert.Null(parsed.Tasks[1].EstimatedCostUsd);
        Assert.Equal(0.0123m, parsed.Totals.EstimatedCostUsd);
        Assert.Equal(0.5, parsed.Totals.SuccessRate);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"schemaVersion\": 99, \"mode\": \"live\", \"modelId\": \"m\", \"providerType\": \"p\"}")]
    public void ResultsJson_RejectsWhatItCannotRead(string json)
        => Assert.Throws<BenchmarkUsageException>(() => ResultsJson.Parse(json));

    [Fact]
    public void Totals_LeaveCostUnknown_WhenNoPriceIsKnown()
    {
        var totals = ResultsTotals.From([Task("a-task", true), Task("b-task", true)]);
        Assert.Null(totals.EstimatedCostUsd);
        Assert.Contains("| — |", MarkdownReportWriter.Write(Results(Task("a-task", true))), StringComparison.Ordinal);
    }

    [Fact]
    public void LiveReport_HasNoScriptedDisclaimer_ScriptedReportHas()
    {
        var live = MarkdownReportWriter.Write(Results(Task("a-task", true)));
        Assert.DoesNotContain(MarkdownReportWriter.ScriptedDisclaimer, live, StringComparison.Ordinal);

        var scripted = MarkdownReportWriter.Write(Results(Task("a-task", true)) with { Mode = "scripted" });
        Assert.Contains(MarkdownReportWriter.ScriptedDisclaimer, scripted, StringComparison.Ordinal);
    }

    [Fact]
    public void Report_EscapesUntrustedText_Everywhere()
    {
        var hostileTask = Task("a-task", false, FailureCategories.VerificationFailed) with
        {
            Title = Hostile,
            Scenario = Hostile,
            StopReason = Hostile,
            CapHit = Hostile,
            Expected = [Hostile],
            ExpectationMet = false,
            ToolCallsByTool = new Dictionary<string, int> { [Hostile] = 1 },
            ChangedFiles = ["nor`mal.js", Hostile, "``` ` ```"],
            Notes = ["model error: " + Hostile, "```\n# Injected heading\n````` five\n<img src=x onerror=alert(1)>"]
        };
        var results = Results(hostileTask) with { ModelId = Hostile, RunnerCommit = Hostile, ProviderType = Hostile, Mode = "scripted" };
        var cleanTask = Task("a-task", false, FailureCategories.VerificationFailed) with
        {
            Scenario = "plain",
            Expected = ["success"],
            ExpectationMet = false,
            ChangedFiles = ["a.js", "b.js", "c.js"],
            Notes = ["one", "two"]
        };
        var clean = Results(cleanTask) with { Mode = "scripted" };

        var report = MarkdownReportWriter.Write(results, ResultsComparison.Build(results, results));
        var baseline = MarkdownReportWriter.Write(clean, ResultsComparison.Build(clean, clean));

        // The hostile text adds no table row, heading or list item: outside the fenced notes the structure is the same.
        Assert.Equal(Structure(baseline), Structure(report));

        // Outside fenced blocks and code spans nothing is left that could be a tag, an image or a link.
        var outside = System.Text.RegularExpressions.Regex.Replace(OutsideFences(report), @"(`+) .*? \1", "CODE");
        Assert.DoesNotContain("<", outside, StringComparison.Ordinal);
        Assert.DoesNotContain("![", outside, StringComparison.Ordinal);
        Assert.DoesNotContain("](", outside.Replace("\\](", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("# Injected heading", outside, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", outside, StringComparison.Ordinal);
        Assert.Contains("\\!\\[pixel\\]", outside, StringComparison.Ordinal);
        Assert.DoesNotContain("second line", outside.Replace(" second line", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);

        // The notes are inside a fence longer than the longest backtick run they contain (five).
        Assert.Contains("\n``````text\n", report, StringComparison.Ordinal);
        Assert.Contains("# Injected heading", report, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("plain.js", "` plain.js `")]
    [InlineData("a`b.js", "`` a`b.js ``")]
    [InlineData("``` ` ```", "```` ``` ` ``` ````")]
    [InlineData("two\nlines", "` two lines `")]
    [InlineData("", "` `")]
    public void CodeSpans_AreSizedForTheBackticksInside(string text, string expected)
        => Assert.Equal(expected, MarkdownEscaper.CodeSpan(text));

    [Theory]
    [InlineData("no backticks", 3)]
    [InlineData("one ` tick", 3)]
    [InlineData("fence ``` inside", 4)]
    [InlineData("`````` six", 7)]
    public void FencedBlocks_UseAFenceLongerThanAnyBacktickRun(string text, int fenceLength)
    {
        var block = MarkdownEscaper.FencedBlock(text);
        var fence = new string('`', fenceLength);
        Assert.StartsWith(fence + "text\n", block, StringComparison.Ordinal);
        Assert.EndsWith("\n" + fence + "\n", block, StringComparison.Ordinal);
    }

    [Fact]
    public void InlineEscaping_NeutralisesStructureLinksImagesHtmlAndLineBreaks()
    {
        var escaped = MarkdownEscaper.Inline("a|b <b>x</b> ![i](u) [l](u) `c` *e* _e_ \\ &amp; line1\r\nline2\u2028line3");
        Assert.Equal("a\\|b &lt;b&gt;x&lt;/b&gt; \\!\\[i\\](u) \\[l\\](u) \\`c\\` \\*e\\* \\_e\\_ \\\\ &amp;amp; line1  line2 line3", escaped);
        Assert.Equal(string.Empty, MarkdownEscaper.Inline(null));
    }

    [Fact]
    public void Secrets_AreRedactedOnTheValues_BeforeJsonOrMarkdownEscaping()
    {
        // A key with characters that JSON (\u002B) and Markdown (\_ \*) would spell differently.
        const string key = "sk+live_ab*cd<ef>|gh";
        var sanitizer = new ReportSanitizer();
        sanitizer.AddSecret(key);
        var task = Task("a-task", false, FailureCategories.ModelError) with
        {
            Title = "title " + key,
            Notes = ["401 for key " + key],
            ChangedFiles = [key + ".txt"],
            ToolCallsByTool = new Dictionary<string, int> { [key] = 1 }
        };
        var results = ResultsSanitizer.Apply(Results(task) with { ModelId = "m-" + key }, sanitizer);

        var json = ResultsJson.Serialize(results);
        var report = MarkdownReportWriter.Write(results, ResultsComparison.Build(results, results));

        foreach (var text in new[] { json, report })
        {
            Assert.DoesNotContain("sk+live", text, StringComparison.Ordinal);
            Assert.DoesNotContain("sk\\u002Blive", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("live_ab", text, StringComparison.Ordinal);
            Assert.DoesNotContain("live\\_ab", text, StringComparison.Ordinal);
            Assert.DoesNotContain("cd<ef", text, StringComparison.Ordinal);
        }
        Assert.Contains("REDACTED", report, StringComparison.Ordinal);
        Assert.Contains("REDACTED", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Comparison_ShowsDeltasRegressionsFixesNewAndRemovedTasks()
    {
        var previous = Results(
            Task("stays", true, roundTrips: 3, tokens: 1000, cost: 0.01m),
            Task("regresses", true, roundTrips: 4),
            Task("gets-fixed", false, FailureCategories.VerificationFailed),
            Task("removed", true));
        var current = Results(
            Task("stays", true, roundTrips: 5, tokens: 1500, cost: 0.03m),
            Task("regresses", false, FailureCategories.CapHit, roundTrips: 9),
            Task("gets-fixed", true),
            Task("brand-new", true));

        var text = ResultsComparison.Build(previous, current);

        Assert.Contains("## Comparison with the previous run", text, StringComparison.Ordinal);
        Assert.Contains("| stays | passed | passed | same | +2 | 0 | +500 | +0.0200 | 0.0 |", text, StringComparison.Ordinal);
        Assert.Contains("| regresses | passed | failed (cap\\_hit) | **regressed** | +5 |", text, StringComparison.Ordinal);
        Assert.Contains("| gets-fixed | failed (verification\\_failed) | passed | fixed |", text, StringComparison.Ordinal);
        Assert.Contains("| brand-new | (not run) | passed | new |", text, StringComparison.Ordinal);
        Assert.Contains("| removed | passed | (not run) | removed |", text, StringComparison.Ordinal);
        Assert.Contains("passed 3 -> 3 (0)", text, StringComparison.Ordinal);
        Assert.Equal(1, ResultsComparison.Regressions(previous, current));
        Assert.DoesNotContain("deltas compare different things", text, StringComparison.Ordinal);

        var otherModel = ResultsComparison.Build(previous with { ModelId = "other" }, current);
        Assert.Contains("deltas compare different things", otherModel, StringComparison.Ordinal);
    }

    [Fact]
    public void Options_ParseTheDocumentedCommandLine()
    {
        var options = BenchmarkOptions.Parse(
            ["--mode", "live", "--task", "a", "--task", "b", "--out", "o", "--compare", "p.json", "--lang", "tr", "--config", "c.json", "--yes", "--allow-agent-code", "--keep-workspaces"]);

        Assert.Equal(BenchmarkMode.Live, options.Mode);
        Assert.Equal(new[] { "a", "b" }, options.TaskIds);
        Assert.Equal("o", options.OutputDirectory);
        Assert.Equal("p.json", options.ComparePath);
        Assert.Equal("tr", options.Language);
        Assert.Equal("c.json", options.ConfigPath);
        Assert.True(options.Yes && options.AllowAgentCode && options.KeepWorkspaces);

        var defaults = BenchmarkOptions.Parse(["--mode", "scripted"]);
        Assert.Equal(BenchmarkMode.Scripted, defaults.Mode);
        Assert.False(defaults.Yes || defaults.AllowAgentCode);
        Assert.Equal(BenchmarkOptions.DefaultOutputDirectory, defaults.OutputDirectory);
    }

    [Theory]
    [InlineData]
    [InlineData("--mode")]
    [InlineData("--mode", "fast")]
    [InlineData("--mode", "scripted", "--lang", "de")]
    [InlineData("--mode", "scripted", "--api-key", "sk-live-PASTED-0123456789")]
    [InlineData("sk-live-PASTED-0123456789")]
    public void Options_RejectBadCommandLines_WithoutEchoingThem(params string[] args)
    {
        var ex = Assert.Throws<BenchmarkUsageException>(() => BenchmarkOptions.Parse(args));
        Assert.DoesNotContain("PASTED", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cli_ListsTasks_ShowsHelp_AndRejectsUnknownTasks()
    {
        var console = new StringWriter();
        Assert.Equal(BenchmarkCli.ExitOk, await new BenchmarkCli(console, _ => null).RunAsync(["--list"]));
        Assert.Contains("todo-module", console.ToString(), StringComparison.Ordinal);

        console = new StringWriter();
        Assert.Equal(BenchmarkCli.ExitOk, await new BenchmarkCli(console, _ => null).RunAsync(["--help"]));
        Assert.Contains("--mode scripted|live", console.ToString(), StringComparison.Ordinal);
        Assert.Contains("--allow-agent-code", console.ToString(), StringComparison.Ordinal);

        console = new StringWriter();
        Assert.Equal(BenchmarkCli.ExitUsage, await new BenchmarkCli(console, _ => null).RunAsync(["--mode", "scripted", "--task", "nope"]));
        Assert.Contains("Unknown task id", console.ToString(), StringComparison.Ordinal);
    }

    /// <summary>The lines that make up Markdown structure outside fenced blocks: tables, headings and list items, by kind.</summary>
    private static List<string> Structure(string markdown) => OutsideFences(markdown)
        .Split('\n')
        .Select(line =>
            line.StartsWith('|') ? "row:" + (line.Count(c => c == '|') - CountEscapedPipes(line))
            : line.StartsWith('#') ? "heading:" + line.TakeWhile(c => c == '#').Count()
            : line.StartsWith("- ", StringComparison.Ordinal) ? "item"
            : line.StartsWith('>') ? "quote"
            : line.Length == 0 ? "blank" : "text")
        .ToList();

    private static int CountEscapedPipes(string line)
    {
        int count = 0;
        for (int i = 1; i < line.Length; i++)
        {
            if (line[i] == '|' && line[i - 1] == '\\') count++;
        }
        return count;
    }

    /// <summary>The report without the content of its fenced blocks (a fence closes only with one at least as long).</summary>
    private static string OutsideFences(string markdown)
    {
        var kept = new List<string>();
        int open = 0;
        foreach (var line in markdown.Split('\n'))
        {
            int ticks = line.TakeWhile(c => c == '`').Count();
            if (open == 0 && ticks >= 3)
            {
                open = ticks;
            }
            else if (open > 0)
            {
                if (ticks >= open && line.Trim('`').Length == 0) open = 0;
            }
            else
            {
                kept.Add(line);
            }
        }
        Assert.Equal(0, open);
        return string.Join('\n', kept);
    }
}
