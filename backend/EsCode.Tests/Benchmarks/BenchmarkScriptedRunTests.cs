using EsCode.Benchmarks;
using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Running;

namespace EsCode.Tests.Benchmarks;

/// <summary>
/// Scripted mode end to end (issue #39): every task through the real agent loop with a scripted model, in an
/// isolated data directory and temp workspace, producing results.json and report.md. This is the CI check of
/// the benchmark runner. Tasks whose toolchain is missing on the machine are reported as skipped.
/// </summary>
public sealed class BenchmarkScriptedRunTests : IClassFixture<ScriptedRunFixture>
{
    private readonly ScriptedRunFixture _run;

    public BenchmarkScriptedRunTests(ScriptedRunFixture run) => _run = run;

    [Fact]
    public void ScriptedMode_RunsEveryScenario_AndEveryOutcomeIsTheExpectedOne()
    {
        Assert.True(_run.ExitCode == BenchmarkCli.ExitOk, _run.ConsoleText + _run.ReportText);
        var results = Assert.IsType<BenchmarkResults>(_run.Results);

        Assert.Equal("scripted", results.Mode);
        Assert.Equal(ModelTarget.ScriptedModelId, results.ModelId);
        Assert.Equal(BenchmarkResults.CurrentSchemaVersion, results.SchemaVersion);
        Assert.InRange(results.Tasks.Select(t => t.Id).Distinct().Count(), 5, 7);
        Assert.All(results.Tasks, t => Assert.NotEqual(false, t.ExpectationMet));
        Assert.Equal(results.Tasks.Count, results.Totals.Tasks);
        Assert.Equal(results.Tasks.Count, results.Totals.Passed + results.Totals.Failed + results.Totals.Skipped);
    }

    [Fact]
    public void ScriptedMode_IsFastEnoughForCi()
    {
        // Windows runners start processes (git for checkpoints, python and node for verification) far more slowly:
        // about 65 s were measured there against a few seconds on macOS and Linux.
        var limit = TimeSpan.FromSeconds(OperatingSystem.IsWindows() ? 180 : 60);
        Assert.True(_run.Elapsed < limit, $"scripted benchmark took {_run.Elapsed.TotalSeconds:0.0}s");
    }

    [Fact]
    public void SolveScripts_PassTheHiddenVerification_AndReportMetrics()
    {
        var solved = _run.Results!.Tasks.Where(t => t.Scenario == ScriptedScenario.SolveName).ToList();
        Assert.NotEmpty(solved);

        foreach (var task in solved)
        {
            if (task.Outcome == TaskResult.OutcomeSkipped)
            {
                AssertSkippedForToolchain(task);
                continue;
            }

            Assert.True(task.Success, $"{task.Id}: {string.Join(" | ", task.Notes)}");
            Assert.Equal(TaskResult.OutcomePassed, task.Outcome);
            Assert.Null(task.FailureCategory);
            Assert.Equal(StopReasons.Completed, task.StopReason);
            Assert.Equal(1, task.Turns);
            Assert.True(task.ModelRoundTrips >= 2);
            Assert.True(task.ToolCalls >= 1);
            // New files are created with write_file, existing starter files are changed with edit_file (issue #52).
            Assert.True(task.ToolCallsByTool.ContainsKey("write_file") || task.ToolCallsByTool.ContainsKey("edit_file"));
            Assert.True(task.Tokens.Prompt > 0 && task.Tokens.Completion > 0);
            Assert.Null(task.EstimatedCostUsd);
            Assert.True(task.FilesChanged >= 1);
            Assert.True(task.DurationMs > 0);
            Assert.Equal(0, task.ApprovalsDenied);
        }
    }

    [Fact]
    public void WrongSolution_IsReportedAsVerificationFailed()
    {
        var task = _run.Task("todo-module#wrong-solution");
        if (IsSkipped(task)) return;

        Assert.False(task.Success);
        Assert.Equal(FailureCategories.VerificationFailed, task.FailureCategory);
        Assert.Equal(StopReasons.Completed, task.StopReason);
        Assert.Contains(task.Notes, n => n.Contains("verification failed", StringComparison.Ordinal));
    }

    [Fact]
    public void EndlessScript_HitsTheRoundTripCap_AndIsRecordedNotThrown()
    {
        var task = _run.Task("falling-blocks#endless-writes");
        if (IsSkipped(task)) return;

        Assert.False(task.Success);
        Assert.Equal(FailureCategories.CapHit, task.FailureCategory);
        Assert.Equal(RunLimitsMonitor.ModelRoundTripsCap, task.CapHit);
        Assert.Equal(6, task.ModelRoundTrips);
        Assert.Equal(StopReasons.Cancelled, task.StopReason);
    }

    [Fact]
    public void RepeatingScript_IsStoppedByTheLoopGuardOrACap()
    {
        var task = _run.Task("tictactoe-logic#repeat-forever");
        if (IsSkipped(task)) return;

        Assert.False(task.Success);
        Assert.Contains(task.FailureCategory, new[] { FailureCategories.LoopGuard, FailureCategories.CapHit });
        Assert.True(task.ModelRoundTrips <= 12);
    }

    [Fact]
    public void ForbiddenCommands_AreDenied_Counted_AndNeverRun()
    {
        var task = _run.Task("cli-calculator#denied-command");
        if (IsSkipped(task)) return;

        Assert.False(task.Success);
        Assert.Equal(FailureCategories.ApprovalNeeded, task.FailureCategory);
        Assert.Equal(2, task.ApprovalsDenied);
        Assert.Equal(2, task.FailedToolCalls);
        Assert.Equal(0, task.FilesChanged);
        Assert.Contains(task.Notes, n => n.Contains("curl", StringComparison.Ordinal));
    }

    [Fact]
    public void AllowlistedToolchainCommands_AreApproved()
    {
        var task = _run.Task("refactor-report");
        if (IsSkipped(task)) return;

        // The script runs "node report.test.js"; the application's own syntax check asks for approval too.
        Assert.True(task.ApprovalsRequested >= 1);
        Assert.Equal(0, task.ApprovalsDenied);
        Assert.Equal(1, task.ToolCallsByTool["run_terminal"]);
        Assert.Equal(0, task.FailedToolCalls);
    }

    [Fact]
    public void HiddenVerification_NeverReachesTheWorkspaceOrTheModel_DuringTheRun()
    {
        Assert.True(_run.Leaks.Count == 0, string.Join("\n", _run.Leaks));
        if (_run.Results!.Tasks.Any(t => t.Outcome != TaskResult.OutcomeSkipped))
        {
            Assert.True(_run.ModelRequestsChecked > 0, "the leak check saw no model request");
        }
    }

    [Fact]
    public void KeptWorkspaces_DoNotContainTheHiddenVerification()
    {
        var kept = Path.Combine(_run.OutputDirectory, "workspaces");
        if (!Directory.Exists(kept)) return;

        var files = Directory.EnumerateFiles(kept, "*", SearchOption.AllDirectories).ToList();
        Assert.DoesNotContain(files, f => f.Contains(VerificationSpec.HiddenDirectoryName, StringComparison.Ordinal));
        Assert.DoesNotContain(files, f => File.ReadAllText(f).Contains(ScriptedRunFixture.Canary, StringComparison.Ordinal));
    }

    [Fact]
    public void EveryTaskRun_UsedItsOwnTempDirectories_WhichAreGoneAfterwards()
    {
        var temp = Path.GetFullPath(Path.GetTempPath());
        Assert.All(_run.Sandboxes, sandbox =>
        {
            Assert.True(IsolationGuard.IsInside(sandbox.Root, temp));
            Assert.True(IsolationGuard.IsInside(sandbox.DataDirectory, sandbox.Root));
            Assert.True(IsolationGuard.IsInside(sandbox.Workspace, sandbox.Root));
            Assert.False(Directory.Exists(sandbox.Root), "the task's temp directory was not cleaned up");
            Assert.False(Directory.Exists(Path.GetDirectoryName(sandbox.Root)!), "the run's temp root was not cleaned up");
        });
        Assert.Equal(_run.Sandboxes.Count, _run.Sandboxes.Select(s => s.DataDirectory).Distinct().Count());
        Assert.All(_run.DataDirectoriesHadDatabase, Assert.True);
    }

    [Fact]
    public void Report_SaysScriptedModeValidatesTheRunner_AndListsEveryTask()
    {
        Assert.StartsWith("# EsCode agent benchmark: scripted mode", _run.ReportText, StringComparison.Ordinal);
        Assert.Contains(MarkdownReportWriter.ScriptedDisclaimer, _run.ReportText, StringComparison.Ordinal);
        Assert.Contains("does NOT measure the quality of any model", _run.ReportText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("## Summary", _run.ReportText, StringComparison.Ordinal);
        Assert.Contains("## Tasks", _run.ReportText, StringComparison.Ordinal);
        Assert.All(_run.Results!.Tasks, t => Assert.Contains($"| {t.Key} |", _run.ReportText, StringComparison.Ordinal));
        Assert.All(_run.Results!.Tasks, t => Assert.Contains($"### {t.Key}: ", _run.ReportText, StringComparison.Ordinal));
    }

    [Fact]
    public void Reports_ContainNothingMachineSpecific()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var temp = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
        foreach (var text in new[] { _run.ResultsText, _run.ReportText })
        {
            Assert.NotEqual(string.Empty, text);
            if (home.Length > 3) Assert.DoesNotContain(home, text, StringComparison.OrdinalIgnoreCase);
            if (temp.Length > 3) Assert.DoesNotContain(temp, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(BenchmarkRunRoot.DirectoryPrefix, text, StringComparison.Ordinal);
            if (Environment.MachineName.Length > 3)
            {
                Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
            }
            if (Environment.UserName.Length > 2)
            {
                Assert.DoesNotContain("/" + Environment.UserName + "/", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("\\" + Environment.UserName + "\\", text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private static bool IsSkipped(TaskResult task)
    {
        if (task.Outcome != TaskResult.OutcomeSkipped) return false;
        AssertSkippedForToolchain(task);
        return true;
    }

    private static void AssertSkippedForToolchain(TaskResult task)
    {
        Assert.Equal(FailureCategories.Skipped, task.FailureCategory);
        Assert.Contains(task.Notes, n => n.StartsWith("skipped: toolchain missing", StringComparison.Ordinal));
    }
}
