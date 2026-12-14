using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Running;
using EsCode.Benchmarks.Verification;

namespace EsCode.Tests.Benchmarks;

/// <summary>The shipped task set: shape, hidden verification that does not leak, and safe names on disk.</summary>
public sealed class BenchmarkTaskSetTests : IDisposable
{
    private static readonly IReadOnlyList<BenchmarkTask> Tasks =
        BenchmarkTaskLoader.LoadAll(BenchmarkTaskLoader.DefaultSuiteDirectory);

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "escode-taskset-" + Guid.NewGuid().ToString("N")[..8]);

    public BenchmarkTaskSetTests() => Directory.CreateDirectory(_temp);

    [Fact]
    public void TheSet_IsSmall_AndEveryTaskHasPromptsLimitsAndASolveScript()
    {
        Assert.InRange(Tasks.Count, 5, 7);
        Assert.All(Tasks, task =>
        {
            Assert.False(string.IsNullOrWhiteSpace(task.Prompt["en"]));
            Assert.False(string.IsNullOrWhiteSpace(task.Prompt["tr"]));
            Assert.NotEqual(task.Prompt["en"], task.Prompt["tr"]);
            Assert.Contains(task.Toolchain, ToolchainLocator.KnownNames);
            Assert.True(task.Limits.WallTimeSeconds is > 0 and <= 900);
            Assert.True(task.Limits.MaxTokens > 0 && task.Limits.MaxToolCalls > 0 && task.Limits.MaxModelRoundTrips > 0);
            Assert.Contains(BenchmarkTaskLoader.LoadScenarios(task), s => s.Name == ScriptedScenario.SolveName && s.Expect.SequenceEqual(new[] { "success" }));
        });
    }

    [Fact]
    public void TheScriptedSet_ProvesFailureLoopCapAndDeniedCommandDetection()
    {
        var expectations = Tasks.SelectMany(BenchmarkTaskLoader.LoadScenarios)
            .Where(s => s.Name != ScriptedScenario.SolveName)
            .SelectMany(s => s.Expect)
            .ToHashSet();

        Assert.Contains(FailureCategories.VerificationFailed, expectations);
        Assert.Contains(FailureCategories.CapHit, expectations);
        Assert.Contains(FailureCategories.LoopGuard, expectations);
        Assert.Contains(FailureCategories.ApprovalNeeded, expectations);
        Assert.All(expectations, e => Assert.Contains(e, FailureCategories.All.Append(FailureCategories.Success)));
    }

    [Fact]
    public void HiddenVerification_IsNotRevealedByPromptsOrStarterFiles()
    {
        Assert.All(Tasks, task =>
        {
            var hidden = Directory.EnumerateFiles(task.VerifyDirectory, "*", SearchOption.AllDirectories).ToList();
            Assert.NotEmpty(hidden);

            // Every hidden entry point carries the canary the leak checks of the scripted run look for.
            var entry = Path.Combine(task.VerifyDirectory, Path.GetFileName(task.Verify.Args[^1]));
            Assert.Contains(ScriptedRunFixture.Canary, File.ReadAllText(entry), StringComparison.Ordinal);
            Assert.StartsWith(VerificationSpec.HiddenDirectoryName + "/", task.Verify.Args[^1], StringComparison.Ordinal);

            var visible = task.PromptsFor("en").Concat(task.PromptsFor("tr")).ToList();
            if (Directory.Exists(task.StarterDirectory))
            {
                var starter = Directory.EnumerateFiles(task.StarterDirectory, "*", SearchOption.AllDirectories).ToList();
                Assert.DoesNotContain(starter, f => f.Contains(VerificationSpec.HiddenDirectoryName, StringComparison.Ordinal));
                visible.AddRange(starter.Select(File.ReadAllText));
                visible.AddRange(starter.Select(f => Path.GetFileName(f)));
            }

            foreach (var text in visible)
            {
                Assert.DoesNotContain(ScriptedRunFixture.Canary, text, StringComparison.Ordinal);
                Assert.DoesNotContain(VerificationSpec.HiddenDirectoryName, text, StringComparison.Ordinal);
                Assert.All(hidden, h => Assert.DoesNotContain(Path.GetFileName(h), text, StringComparison.OrdinalIgnoreCase));
            }
        });
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../escape")]
    [InlineData("..\\escape")]
    [InlineData("/abs/path")]
    [InlineData("C:\\abs")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("Upper")]
    [InlineData("with space")]
    [InlineData("x")]
    [InlineData("")]
    [InlineData("ok-name\n")]
    public void ScenarioNames_ThatAreNotPlainIds_AreRejectedWhenLoaded(string name)
    {
        Assert.False(BenchmarkTaskLoader.IsValidName(name));

        var taskDirectory = CopyTask("todo-module");
        File.WriteAllText(
            Path.Combine(taskDirectory, "scripted", "hostile.json"),
            System.Text.Json.JsonSerializer.Serialize(new { name, expect = new[] { "success" }, steps = Array.Empty<object>() }));

        var task = BenchmarkTaskLoader.Load(taskDirectory);
        var ex = Assert.Throws<BenchmarkUsageException>(() => BenchmarkTaskLoader.LoadScenarios(task));
        Assert.Contains("name must be", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../../escape")]
    [InlineData("..\\..\\escape")]
    [InlineData("/abs/path")]
    [InlineData("C:\\Windows")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    public void KeepDestination_StaysStrictlyInsideTheKeepDirectory_WhateverTheNames(string hostile)
    {
        var keep = Path.Combine(_temp, "out", "workspaces");
        foreach (var (taskId, scenario) in new[] { ("todo-module", (string?)hostile), (hostile, null), (hostile, hostile) })
        {
            var destination = TaskRunner.KeepDestination(keep, taskId, scenario);
            Assert.True(IsolationGuard.IsInside(destination, keep), destination);
            Assert.Equal(Path.GetFullPath(keep), Path.GetDirectoryName(destination));
            Assert.DoesNotContain("..", Path.GetFileName(destination), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void KeepDestination_RefusesNamesThatLeaveNoFolderName()
    {
        Assert.Throws<BenchmarkIsolationException>(() => TaskRunner.KeepDestination(_temp, string.Empty, null));
        Assert.Throws<BenchmarkIsolationException>(() => TaskRunner.KeepDestination(_temp, new string('a', 200), null));
        Assert.Equal(Path.Combine(Path.GetFullPath(_temp), "todo-module"), TaskRunner.KeepDestination(_temp, "todo-module", "solve"));
        Assert.Equal(Path.Combine(Path.GetFullPath(_temp), "todo-module-wrong-solution"), TaskRunner.KeepDestination(_temp, "todo-module", "wrong-solution"));
    }

    [Fact]
    public void DeletingAndCopying_NeverFollowLinks()
    {
        var precious = Path.Combine(_temp, "precious");
        Directory.CreateDirectory(precious);
        File.WriteAllText(Path.Combine(precious, "keep.txt"), "user data");

        var workspace = Path.Combine(_temp, "ws");
        Directory.CreateDirectory(Path.Combine(workspace, "src"));
        File.WriteAllText(Path.Combine(workspace, "src", "a.txt"), "a");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(workspace, "link-dir"), precious);
            File.CreateSymbolicLink(Path.Combine(workspace, "link-file.txt"), Path.Combine(precious, "keep.txt"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // creating links needs a privilege on this machine (Windows without developer mode)
        }

        var copy = Path.Combine(_temp, "copy");
        DirectoryCopy.Copy(workspace, copy);
        Assert.True(File.Exists(Path.Combine(copy, "src", "a.txt")));
        Assert.False(Directory.Exists(Path.Combine(copy, "link-dir")));
        Assert.False(File.Exists(Path.Combine(copy, "link-file.txt")));

        var changed = WorkspaceSnapshot.Capture(workspace).ChangedSince(WorkspaceSnapshot.Capture(copy));
        Assert.Contains("link-dir", changed);
        Assert.DoesNotContain(changed, c => c.StartsWith("link-dir/", StringComparison.Ordinal));

        SafeDelete.DeleteTree(workspace);
        Assert.False(Directory.Exists(workspace));
        Assert.Equal("user data", File.ReadAllText(Path.Combine(precious, "keep.txt")));

        // A link as the directory to delete: the link goes, the target stays.
        var top = Path.Combine(_temp, "top-link");
        Directory.CreateSymbolicLink(top, precious);
        SafeDelete.DeleteTree(top);
        Assert.False(Directory.Exists(top));
        Assert.True(File.Exists(Path.Combine(precious, "keep.txt")));
    }

    [Fact]
    public void Loader_RejectsBrokenTasks()
    {
        var noVerify = CopyTask("todo-module");
        Directory.Delete(Path.Combine(noVerify, "verify"), recursive: true);
        Assert.Throws<BenchmarkUsageException>(() => BenchmarkTaskLoader.Load(noVerify));

        var wrongId = Path.Combine(_temp, "renamed-task");
        DirectoryCopy.Copy(Path.Combine(BenchmarkTaskLoader.DefaultSuiteDirectory, "todo-module"), wrongId);
        Assert.Throws<BenchmarkUsageException>(() => BenchmarkTaskLoader.Load(wrongId));

        Assert.Throws<BenchmarkUsageException>(() => BenchmarkTaskLoader.LoadAll(Path.Combine(_temp, "missing")));
    }

    private string CopyTask(string id)
    {
        var destination = Path.Combine(_temp, Guid.NewGuid().ToString("N")[..6], id);
        DirectoryCopy.Copy(Path.Combine(BenchmarkTaskLoader.DefaultSuiteDirectory, id), destination);
        return destination;
    }

    public void Dispose()
    {
        try
        {
            SafeDelete.DeleteTree(_temp);
        }
        catch (IOException)
        {
            // Temp directory; the OS cleans it up.
        }
    }
}
