using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Running;
using EsCode.Benchmarks.Verification;
using EsCode.Infrastructure.Persistence;

namespace EsCode.Tests.Benchmarks;

/// <summary>The runner refuses to work on the user's data directory or outside the temp root it created.</summary>
public sealed class BenchmarkIsolationTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "escode-isolation-" + Guid.NewGuid().ToString("N")[..8]);
    private static readonly BenchmarkApprovalPolicy Policy = BenchmarkApprovalPolicy.ForToolchain("node", allowAgentCode: false);

    private readonly string _runRoot;
    private readonly string _userData;

    public BenchmarkIsolationTests()
    {
        _runRoot = Path.Combine(_temp, BenchmarkRunRoot.DirectoryPrefix + "abc");
        _userData = Path.Combine(_temp, "home", "EsCode");
        Directory.CreateDirectory(_runRoot);
    }

    private BenchmarkSandbox Sandbox(string? data = null, string? workspace = null) => new(
        Path.Combine(_runRoot, "t01"),
        data ?? Path.Combine(_runRoot, "t01", "data"),
        workspace ?? Path.Combine(_runRoot, "t01", "ws"),
        Path.Combine(_runRoot, "t01", "scratch"));

    private void Check(BenchmarkSandbox sandbox, AppDataPaths resolved, string? runRoot = null) =>
        IsolationGuard.EnsureIsolated(runRoot ?? _runRoot, sandbox, resolved, _temp, _userData);

    [Fact]
    public void Accepts_ARunInsideItsOwnTempRoot()
    {
        var sandbox = Sandbox();
        Check(sandbox, new AppDataPaths(sandbox.DataDirectory, isOverridden: true));
    }

    [Fact]
    public void Refuses_WhenTheDataDirectoryWasNotOverridden()
    {
        var sandbox = Sandbox();
        var ex = Assert.Throws<BenchmarkIsolationException>(
            () => Check(sandbox, new AppDataPaths(sandbox.DataDirectory, isOverridden: false)));
        Assert.Contains("default location", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_TheDefaultUserDataDirectory_EvenWhenItIsPassedAsAnOverride()
    {
        var sandbox = Sandbox(data: _userData);
        var ex = Assert.Throws<BenchmarkIsolationException>(
            () => Check(sandbox, new AppDataPaths(_userData, isOverridden: true)));
        Assert.Contains("user's default location", ex.Message, StringComparison.Ordinal);

        var below = Path.Combine(_userData, "bench");
        Assert.Throws<BenchmarkIsolationException>(
            () => Check(Sandbox(data: below), new AppDataPaths(below, isOverridden: true)));
    }

    [Fact]
    public void Refuses_ADataDirectoryThatIsNotTheRunsOwn()
    {
        var elsewhere = Path.Combine(_temp, "other-data");
        Assert.Throws<BenchmarkIsolationException>(
            () => Check(Sandbox(), new AppDataPaths(elsewhere, isOverridden: true)));
        Assert.Throws<BenchmarkIsolationException>(
            () => Check(Sandbox(data: elsewhere), new AppDataPaths(elsewhere, isOverridden: true)));
    }

    [Fact]
    public void Refuses_AWorkspaceOutsideTheTempRoot()
    {
        var sandbox = Sandbox(workspace: Path.Combine(_temp, "my-project"));
        var ex = Assert.Throws<BenchmarkIsolationException>(
            () => Check(sandbox, new AppDataPaths(sandbox.DataDirectory, isOverridden: true)));
        Assert.Contains("workspace", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_AWorkspaceThatIsTheDataDirectory()
    {
        var sandbox = Sandbox();
        var same = sandbox with { Workspace = sandbox.DataDirectory };
        Assert.Throws<BenchmarkIsolationException>(
            () => Check(same, new AppDataPaths(sandbox.DataDirectory, isOverridden: true)));
    }

    [Theory]
    [InlineData("escode-bench-abc", false)] // right name, but not below the temp directory
    [InlineData("not-a-benchmark-root", true)] // below the temp directory, but not created by the runner
    public void Refuses_ARootTheRunnerDidNotCreateUnderTemp(string name, bool underTemp)
    {
        var root = underTemp ? Path.Combine(_temp, name) : Path.Combine(Path.GetDirectoryName(_temp)!, "elsewhere", name);
        var sandbox = new BenchmarkSandbox(
            Path.Combine(root, "t"), Path.Combine(root, "t", "data"), Path.Combine(root, "t", "ws"), Path.Combine(root, "t", "scratch"));
        Assert.Throws<BenchmarkIsolationException>(
            () => Check(sandbox, new AppDataPaths(sandbox.DataDirectory, isOverridden: true), root));
    }

    [Fact]
    public void TheRealGuard_KnowsTheUsersDefaultDataDirectory()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EsCode");
        Assert.Equal(Path.GetFullPath(expected), IsolationGuard.DefaultUserDataDirectory);
    }

    [Fact]
    public void Host_RefusesAWorkspaceOutsideTheRunRoot_BeforeAnyDatabaseIsCreated()
    {
        using var runRoot = BenchmarkRunRoot.Create();
        var sandbox = runRoot.CreateSandbox("guard");
        var outside = sandbox with { Workspace = Path.Combine(_temp, "outside-workspace") };
        using var monitor = new RunLimitsMonitor(new BenchmarkLimits());

        Assert.Throws<BenchmarkIsolationException>(
            () => BenchmarkHost.Create(runRoot.Path, outside, ModelTarget.Scripted(), monitor, modelClient: null, Policy));
        Assert.False(File.Exists(sandbox.DatabasePath));
    }

    [Fact]
    public void Host_ResolvesTheRunsOwnDataDirectory_AndLeavesOutWebFetch()
    {
        using var runRoot = BenchmarkRunRoot.Create();
        var sandbox = runRoot.CreateSandbox("host");
        using var monitor = new RunLimitsMonitor(new BenchmarkLimits());
        using (var host = BenchmarkHost.Create(runRoot.Path, sandbox, ModelTarget.Scripted(), monitor, modelClient: null, Policy))
        {
            var paths = host.Get<EsCode.Application.Interfaces.IAppDataPaths>();
            Assert.True(paths.IsOverridden);
            Assert.Equal(Path.GetFullPath(sandbox.DataDirectory), paths.DataRoot);

            var tools = host.Get<IEnumerable<EsCode.Application.Interfaces.IToolHandler>>().Select(t => t.Name).ToList();
            Assert.DoesNotContain("web_fetch", tools);
            Assert.DoesNotContain("web_search", tools);
            Assert.Contains("write_file", tools);
            Assert.Contains("run_terminal", tools);
            Assert.IsType<BenchmarkTerminalService>(host.Get<EsCode.Application.Interfaces.ITerminalService>());
        }

        BenchmarkRunRoot.DeleteDirectory(sandbox.Root);
        Assert.False(Directory.Exists(sandbox.Root));
    }

    [Fact]
    public async Task ATaskWhoseToolchainIsMissing_IsSkipped_NotFailed_AndNothingRuns()
    {
        var task = BenchmarkTaskLoader.LoadAll(BenchmarkTaskLoader.DefaultSuiteDirectory).First(t => t.Id == "todo-module");
        var settings = new BenchmarkRunSettings
        {
            Mode = BenchmarkMode.Scripted,
            Tasks = [task],
            Target = ModelTarget.Scripted(),
            Toolchains = new ToolchainLocator(isAvailable: _ => false)
        };

        var results = await new BenchmarkRunner(settings).RunAsync();

        Assert.All(results.Tasks, t =>
        {
            Assert.Equal(TaskResult.OutcomeSkipped, t.Outcome);
            Assert.Equal(FailureCategories.Skipped, t.FailureCategory);
            Assert.False(t.Success);
            Assert.Null(t.ExpectationMet);
            Assert.Equal(0, t.ModelRoundTrips);
            Assert.Contains("skipped: toolchain missing (node)", t.Notes);
        });
        Assert.Equal(results.Tasks.Count, results.Totals.Skipped);
        Assert.Null(results.Totals.SuccessRate);
        Assert.Empty(results.Toolchains);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // Temp directory; the OS cleans it up.
        }
    }
}
