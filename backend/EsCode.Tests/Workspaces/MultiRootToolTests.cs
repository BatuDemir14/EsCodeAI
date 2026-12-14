using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Workspaces;

/// <summary>The real tools, through the real broker, against a workspace made of two temp folders.</summary>
public sealed class MultiRootToolTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private readonly TwoRootWorkspace _two = new();

    public MultiRootToolTests()
    {
        _two.Write(_two.ApiPath, "src/a.cs", "class OrderController { /* api-marker */ }");
        _two.Write(_two.MobilPath, "App.tsx", "export const App = () => 'mobil-marker';");
        _two.Write(_two.MobilPath, "screens/Home.tsx", "export const Home = () => 'OrderController client';");
    }

    public void Dispose()
    {
        _host.Dispose();
        _two.Dispose();
    }

    private async Task<ToolExecutionRecord> CallAsync(string tool, string argsJson, Workspace? workspace = null)
    {
        var settings = await _host.Get<ISettingsService>().GetSettingsAsync();
        settings.TerminalApprovalPolicy = "auto_all";
        settings.RequireApprovalForMutatingCommands = false;
        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");
        var context = new ToolExecutionContext(workspace ?? _two.Workspace, mode, settings, "multi-root-session");
        return await _host.Get<IToolBroker>().ExecuteToolAsync(new LlmToolCall("c1", tool, argsJson), context);
    }

    [Fact]
    public async Task ReadFile_ReadsFromTheAddressedRoot()
    {
        var api = await CallAsync("read_file", """{"path":"api:src/a.cs"}""");
        var mobil = await CallAsync("read_file", """{"path":"mobil:App.tsx"}""");

        Assert.True(api.Success, api.ResultContent);
        Assert.Contains("api-marker", api.ResultContent);
        Assert.True(mobil.Success, mobil.ResultContent);
        Assert.Contains("mobil-marker", mobil.ResultContent);
    }

    [Fact]
    public async Task WriteFile_WritesIntoTheAddressedRoot_AndRecordsTheRootOnTheDiff()
    {
        var api = await CallAsync("write_file", """{"path":"api:src/New.cs","content":"class New {}"}""");
        var mobil = await CallAsync("write_file", """{"path":"mobil:Other.tsx","content":"export const App = 2;"}""");

        Assert.True(api.Success, api.ResultContent);
        Assert.True(mobil.Success, mobil.ResultContent);
        Assert.Equal("class New {}", File.ReadAllText(Path.Combine(_two.ApiPath, "src", "New.cs")));
        Assert.Equal("export const App = 2;", File.ReadAllText(Path.Combine(_two.MobilPath, "Other.tsx")));
        Assert.False(File.Exists(Path.Combine(_two.ApiPath, "Other.tsx")));
        Assert.False(File.Exists(Path.Combine(_two.MobilPath, "src", "New.cs")));

        var diffs = await _host.Get<IDiffReviewService>().GetDiffsAsync(status: DiffReviewStatus.Pending);
        var apiDiff = Assert.Single(diffs, d => d.RelativePath == "src/New.cs");
        var mobilDiff = Assert.Single(diffs, d => d.RelativePath == "Other.tsx");
        Assert.Equal(("api", _two.ApiPath, true), (apiDiff.RootName, apiDiff.WorkspacePath, apiDiff.IsNewFile));
        Assert.Equal(("mobil", _two.MobilPath, true), (mobilDiff.RootName, mobilDiff.WorkspacePath, mobilDiff.IsNewFile));
        Assert.Equal(_two.Workspace.Roots[1].Id, mobilDiff.RootId);
        Assert.Equal(_two.Workspace.Id, mobilDiff.WorkspaceId);
    }

    [Fact]
    public async Task EditAndBatchWrite_WorkAcrossRoots()
    {
        var edit = await CallAsync("edit_file", """{"path":"mobil:App.tsx","target":"mobil-marker","replacement":"edited"}""");
        var batch = await CallAsync("batch_write_files",
            """{"files":[{"path":"api:README.md","content":"api docs"},{"path":"mobil:README.md","content":"mobil docs"}]}""");

        Assert.True(edit.Success, edit.ResultContent);
        Assert.True(batch.Success, batch.ResultContent);
        Assert.Contains("'edited'", File.ReadAllText(Path.Combine(_two.MobilPath, "App.tsx")));
        Assert.Equal("api docs", File.ReadAllText(Path.Combine(_two.ApiPath, "README.md")));
        Assert.Equal("mobil docs", File.ReadAllText(Path.Combine(_two.MobilPath, "README.md")));
    }

    [Fact]
    public async Task RejectingADiff_RestoresTheFileInItsOwnRoot()
    {
        _two.Write(_two.ApiPath, "App.tsx", "api copy stays");
        await CallAsync("edit_file", """{"path":"mobil:App.tsx","target":"mobil-marker","replacement":"changed"}""");
        var diffs = _host.Get<IDiffReviewService>();
        var diff = Assert.Single(await diffs.GetDiffsAsync(_two.MobilPath, DiffReviewStatus.Pending));

        await diffs.RejectDiffAsync(diff.Id);

        Assert.Contains("mobil-marker", File.ReadAllText(Path.Combine(_two.MobilPath, "App.tsx")));
        Assert.Equal("api copy stays", File.ReadAllText(Path.Combine(_two.ApiPath, "App.tsx")));
    }

    [Fact]
    public async Task SearchCode_SearchesEveryRoot_AndCanBeNarrowedToOne()
    {
        var all = await CallAsync("search_code", """{"query":"OrderController"}""");
        Assert.True(all.Success, all.ResultContent);
        Assert.Contains("api:src/a.cs:1:", all.ResultContent);
        Assert.Contains("mobil:screens/Home.tsx:1:", all.ResultContent);

        var onlyMobil = await CallAsync("search_code", """{"query":"OrderController","path":"mobil:"}""");
        Assert.Contains("mobil:screens/Home.tsx", onlyMobil.ResultContent);
        Assert.DoesNotContain("api:", onlyMobil.ResultContent);

        var subFolder = await CallAsync("search_code", """{"query":"mobil-marker","path":"mobil:screens"}""");
        Assert.Contains("No matches", subFolder.ResultContent);
    }

    [Fact]
    public async Task ListDirectory_WithoutPath_ListsTheRoots_AndWithAddressListsInsideOne()
    {
        var roots = await CallAsync("list_directory", "{}");
        Assert.True(roots.Success, roots.ResultContent);
        Assert.Contains($"[ROOT] api: ({_two.ApiPath})", roots.ResultContent);
        Assert.Contains($"[ROOT] mobil: ({_two.MobilPath})", roots.ResultContent);
        Assert.Equal(roots.ResultContent, (await CallAsync("list_directory", """{"path":"."}""")).ResultContent);

        var api = await CallAsync("list_directory", """{"path":"api:"}""");
        Assert.Contains("[DIR]  src/", api.ResultContent);
        Assert.DoesNotContain("App.tsx", api.ResultContent);

        var mobil = await CallAsync("list_directory", """{"path":"mobil:screens"}""");
        Assert.Contains("[FILE] Home.tsx", mobil.ResultContent);
    }

    [Theory]
    [InlineData("read_file", """{"path":"api:../../etc/passwd"}""")]
    [InlineData("read_file", """{"path":"api:../mobil/App.tsx"}""")]
    [InlineData("read_file", """{"path":"/etc/passwd"}""")]
    [InlineData("write_file", """{"path":"api:../../escaped.txt","content":"x"}""")]
    [InlineData("write_file", """{"path":"mobil:../api/src/a.cs","content":"x"}""")]
    [InlineData("edit_file", """{"path":"api:../mobil/App.tsx","target":"mobil-marker","replacement":"x"}""")]
    [InlineData("batch_write_files", """{"files":[{"path":"api:../../escaped.txt","content":"x"}]}""")]
    [InlineData("list_directory", """{"path":"api:../.."}""")]
    [InlineData("search_code", """{"query":"marker","path":"api:../mobil"}""")]
    public async Task PathsThatLeaveTheirRoot_AreRejected(string tool, string argsJson)
    {
        var before = Snapshot();

        var result = await CallAsync(tool, argsJson);

        Assert.False(result.Success);
        Assert.False(result.Allowed);
        Assert.Contains("Security Violation", result.ResultContent);
        Assert.Equal(before, Snapshot());
        Assert.False(File.Exists(Path.Combine(_two.BaseDir, "escaped.txt")));
    }

    [Theory]
    [InlineData("read_file", """{"path":"src/a.cs"}""", "Ambiguous path")]
    [InlineData("write_file", """{"path":"App.tsx","content":"x"}""", "Ambiguous path")]
    [InlineData("read_file", """{"path":"web:index.html"}""", "Unknown workspace root")]
    [InlineData("write_file", """{"path":"web:index.html","content":"x"}""", "Unknown workspace root")]
    public async Task AmbiguousOrUnknownRoot_IsReportedToTheModel_AndNothingIsWritten(string tool, string argsJson, string expected)
    {
        var before = Snapshot();

        var result = await CallAsync(tool, argsJson);

        Assert.False(result.Success);
        Assert.Contains(expected, result.ResultContent);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task RunTerminal_DefaultsToFirstRoot_AndHonoursRootParameter()
    {
        _two.Write(_two.ApiPath, "only-in-api.txt", "a");
        _two.Write(_two.MobilPath, "only-in-mobil.txt", "m");
        var list = OperatingSystem.IsWindows() ? "dir" : "ls";

        var first = await CallAsync("run_terminal", $$"""{"command":"{{list}}"}""");
        var mobil = await CallAsync("run_terminal", $$"""{"command":"{{list}}","root":"mobil"}""");
        var unknown = await CallAsync("run_terminal", $$"""{"command":"{{list}}","root":"web"}""");

        Assert.Contains("only-in-api.txt", first.ResultContent);
        Assert.DoesNotContain("only-in-mobil.txt", first.ResultContent);
        Assert.Contains("only-in-mobil.txt", mobil.ResultContent);
        Assert.DoesNotContain("only-in-api.txt", mobil.ResultContent);
        Assert.False(unknown.Success);
        Assert.Contains("unknown workspace root 'web'", unknown.ResultContent);
    }

    [Fact]
    public async Task PlanGuard_AlsoBlocksPlanFilesAddressedThroughARoot()
    {
        var runner = (EsCode.Application.Services.Agent.ToolLoopRunner)_host.Get<IToolLoopRunner>();
        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");
        var context = new ToolExecutionContext(_two.Workspace, mode, new AppSettings(), "plan-guard-session");

        var (record, diffs) = await runner.ExecuteToolAsync(
            new LlmToolCall("c1", "write_file", """{"path":"api:plans/second-plan.md","content":"# plan"}"""),
            context, isApprovedPlanExecution: true, approvedPlanPath: "plans/first-plan.md");

        Assert.False(record.Allowed);
        Assert.Contains("Plan Guard Blocked", record.ResultContent);
        Assert.Empty(diffs);
        Assert.False(File.Exists(Path.Combine(_two.ApiPath, "plans", "second-plan.md")));
    }

    [Fact]
    public async Task SingleRootWorkspace_KeepsPlainRelativePaths()
    {
        var single = Workspace.SingleRoot(_two.ApiPath);

        var read = await CallAsync("read_file", """{"path":"src/a.cs"}""", single);
        var list = await CallAsync("list_directory", "{}", single);
        var search = await CallAsync("search_code", """{"query":"OrderController"}""", single);
        var write = await CallAsync("write_file", """{"path":"src/b.cs","content":"class B {}"}""", single);

        Assert.Contains("api-marker", read.ResultContent);
        Assert.Contains("[DIR]  src/", list.ResultContent);
        Assert.StartsWith("src/a.cs:1:", search.ResultContent);
        Assert.True(write.Success, write.ResultContent);
        Assert.Contains("src/b.cs", write.ResultContent);
        Assert.DoesNotContain("api:src/b.cs", write.ResultContent);
        Assert.True(File.Exists(Path.Combine(_two.ApiPath, "src", "b.cs")));
    }

    private string Snapshot() =>
        string.Join("\n", Directory.EnumerateFiles(_two.BaseDir, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => $"{Path.GetRelativePath(_two.BaseDir, f)}={File.ReadAllText(f)}"));
}
