using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.CodeIndex;
using EsCode.Tests.Agent;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// Index a temporary sample project, then query it through the five <c>code_*</c> tools, change it and check
/// the incremental update, and check what must never be indexed. The index lives in the test host's temp
/// data directory.
/// </summary>
public sealed class CodeIndexIntegrationTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private readonly ICodeIndexService _index;
    private readonly string _root;

    public CodeIndexIntegrationTests()
    {
        _index = _host.Get<ICodeIndexService>();
        _root = _host.Workspace;
        SampleProject.WriteTo(_root);
    }

    public void Dispose() => _host.Dispose();

    private async Task<string> CallAsync(string tool, string argumentsJson, Workspace? workspace = null)
    {
        var modes = _host.Get<IModePolicyService>();
        var settings = await _host.Get<ISettingsService>().GetSettingsAsync();
        var ask = await modes.GetModeAsync("ask");
        var record = await _host.Get<IToolBroker>().ExecuteToolAsync(
            new LlmToolCall("call-1", tool, argumentsJson),
            new ToolExecutionContext(workspace ?? Workspace.SingleRoot(_root), ask!, settings));
        Assert.True(record.Allowed, record.ResultContent);
        Assert.True(record.Success, record.ResultContent);
        return record.ResultContent;
    }

    [Fact]
    public async Task Build_ThenEachOfTheFiveTools_ReturnsTheExpectedResult()
    {
        var run = await _index.BuildAsync(_root, force: false);

        Assert.Equal(13, run.ScannedFiles);
        Assert.Equal(13, run.ProcessedFiles);
        var status = _index.GetStatus(_root);
        Assert.True(status.Exists);
        Assert.Equal(CodeIndexStatus.StateReady, status.State);
        Assert.Equal(13, status.FileCount);
        Assert.True(status.SymbolCount >= 20, $"symbols: {status.SymbolCount}");
        Assert.NotNull(status.LastUpdatedUtc);
        Assert.Null(status.Warning);

        var search = await CallAsync("code_search_symbols", """{"query":"Circle"}""");
        Assert.Contains("src/Shapes/Circle.cs:3-8  class Circle  |  public sealed class Circle : IShape", search);
        Assert.Contains("src/Shapes/Canvas.cs:11-11  method Canvas.NewCircle", search);

        var definition = await CallAsync("code_definition", """{"symbol":"request"}""");
        Assert.Equal(
            "web/src/http.ts:5-7  function request  |  function request(url: string, options: HttpOptions): Promise<string>",
            definition);
        Assert.StartsWith("src/Shapes/Circle.cs:7-7  method Circle.Area", await CallAsync("code_definition", """{"symbol":"Circle.Area"}"""));

        var references = await CallAsync("code_references", """{"symbol":"IShape"}""");
        Assert.Equal(
            string.Join("\n",
                "src/Shapes/Circle.cs:3  implements IShape  (in Circle)",
                "src/Shapes/Canvas.cs:7  references IShape  (in Canvas)",
                "src/Shapes/Canvas.cs:9  references IShape  (in Canvas.Add)"),
            references);
        Assert.Contains("web/src/api.ts:6  calls request  (in ApiClient.load)", await CallAsync("code_references", """{"symbol":"request"}"""));
        Assert.Contains("tools/export.py:4  inherits Report  (in CsvReport)", await CallAsync("code_references", """{"symbol":"Report"}"""));

        var outline = await CallAsync("code_file_outline", """{"path":"tools/export.py"}""");
        Assert.Equal(
            string.Join("\n",
                "tools/export.py:4-6  class CsvReport  |  class CsvReport(Report)",
                "tools/export.py:5-6  method CsvReport.render  |  def render(self)",
                "tools/export.py:9-10  function format_rows  |  def format_rows(report: Report) -> str"),
            outline);

        Assert.Equal(
            "web/src/api.ts:1  imports ./http",
            await CallAsync("code_dependents", """{"path":"web/src/http.ts"}"""));
        Assert.Equal(
            "web/scripts/build.js:1  imports ./runner",
            await CallAsync("code_dependents", """{"path":"web/scripts/runner.js"}"""));
        Assert.Equal(
            "tools/export.py:1  imports .models",
            await CallAsync("code_dependents", """{"path":"tools/models.py"}"""));
        var csharpDependents = await CallAsync("code_dependents", """{"path":"src/Shapes/IShape.cs"}""");
        Assert.Contains("src/Shapes/Canvas.cs:7  references IShape", csharpDependents);
        Assert.Contains("src/Shapes/Circle.cs:3  implements IShape", csharpDependents);
    }

    [Fact]
    public async Task UnsupportedLanguage_GetsAFileRecordAndRegexSymbols()
    {
        await _index.BuildAsync(_root, force: false);

        Assert.Equal("cmd/main.go:3-3  function Serve  |  func Serve() {}", await CallAsync("code_file_outline", """{"path":"cmd/main.go"}"""));
        Assert.Contains("No symbols recorded", await CallAsync("code_file_outline", """{"path":"docs/notes.md"}"""));
    }

    [Fact]
    public async Task ChangingOneFile_ReprocessesOnlyThatFile_AndDeletingAFileRemovesItsRecords()
    {
        await _index.BuildAsync(_root, force: false);

        var unchanged = await _index.BuildAsync(_root, force: false);
        Assert.Equal(0, unchanged.ProcessedFiles);
        Assert.Equal(13, unchanged.ScannedFiles);

        SampleProject.Write(_root, "src/Shapes/MathHelper.cs", """
            namespace Shapes;

            public static class MathHelper
            {
                public static double Square(double value) => value * value;

                public static double Cube(double value) => value * value * value;
            }
            """);
        var changed = await _index.BuildAsync(_root, force: false);
        Assert.Equal(1, changed.ProcessedFiles);
        Assert.Equal(0, changed.RemovedFiles);
        Assert.Single(_index.FindDefinitions(_root, "Cube", 10));

        // Same bytes, newer timestamp: the content hash decides, nothing is re-extracted.
        File.SetLastWriteTimeUtc(Path.Combine(_root, "src", "Shapes", "Circle.cs"), DateTime.UtcNow.AddMinutes(5));
        var touched = await _index.BuildAsync(_root, force: false);
        Assert.Equal(0, touched.ProcessedFiles);

        SampleProject.Delete(_root, "src/Shapes/MathHelper.cs");
        var deleted = await _index.BuildAsync(_root, force: false);
        Assert.Equal(0, deleted.ProcessedFiles);
        Assert.Equal(1, deleted.RemovedFiles);
        Assert.Empty(_index.FindDefinitions(_root, "Cube", 10));
        Assert.Empty(_index.FindDefinitions(_root, "MathHelper", 10));
        Assert.Empty(_index.GetFileOutline(_root, "src/Shapes/MathHelper.cs", 10));
        Assert.Equal(12, _index.GetStatus(_root).FileCount);

        var forced = await _index.BuildAsync(_root, force: true);
        Assert.Equal(12, forced.ProcessedFiles);
    }

    [Fact]
    public async Task FileWrittenThroughTheWorkspaceService_IsIndexedAtOnce()
    {
        await _index.BuildAsync(_root, force: false);
        var workspace = _host.Get<IWorkspaceService>();

        await workspace.WriteFileDirectAsync(_root, "src/Shapes/Square.cs", "namespace Shapes;\npublic class Square : IShape { public double Area() => 1; }\n");

        Assert.Single(_index.FindDefinitions(_root, "Square", 10), s => s.Kind == "class");
        Assert.Equal(1, _index.GetStatus(_root).LastRun!.ProcessedFiles);
        Assert.Contains(_index.FindReferences(_root, "IShape", 50), r => r.Path == "src/Shapes/Square.cs");

        await workspace.DeletePathAsync(_root, "src/Shapes/Square.cs");
        Assert.DoesNotContain(_index.FindDefinitions(_root, "Square", 10), s => s.Kind == "class");
        Assert.Empty(_index.GetFileOutline(_root, "src/Shapes/Square.cs", 10));
    }

    [Fact]
    public async Task WritingAFile_WithoutAnIndex_CreatesNoIndex()
    {
        await _host.Get<IWorkspaceService>().WriteFileDirectAsync(_root, "src/New.cs", "class New { }");

        Assert.False(_index.HasIndex(_root));
        Assert.Equal(CodeIndexStatus.StateNone, _index.GetStatus(_root).State);
    }

    [Fact]
    public async Task IgnoredSecretBinaryLargeAndLinkedFiles_AreNotInTheIndex()
    {
        SampleProject.Write(_root, ".gitignore", "generated/\n*.gen.cs\n/web/dist\n");
        SampleProject.Write(_root, "generated/Out.cs", "class GeneratedOut { }");
        SampleProject.Write(_root, "src/Model.gen.cs", "class GeneratedModel { }");
        SampleProject.Write(_root, "web/dist/bundle.js", "function bundled() {}");
        SampleProject.Write(_root, "web/.gitignore", "coverage/\n");
        SampleProject.Write(_root, "web/coverage/report.js", "function covered() {}");
        SampleProject.Write(_root, "node_modules/pkg/index.js", "function vendored() {}");
        SampleProject.Write(_root, ".env", "API_KEY=class SecretKey\n");
        SampleProject.Write(_root, ".env.local", "TOKEN=1\n");
        SampleProject.Write(_root, "web/.env.production", "TOKEN=2\n");
        SampleProject.Write(_root, "src/Huge.cs", "class Huge { }\n" + new string('/', 1024 * 1024));
        File.WriteAllBytes(Path.Combine(_root, "src", "Blob.cs"), [(byte)'c', 0, 1, 2, 0, (byte)'x']);

        var outside = Path.Combine(Path.GetDirectoryName(_root)!, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "Leaked.cs"), "class LeakedOutside { }");
        bool linked = TryCreateLinks(outside);

        await _index.BuildAsync(_root, force: false);

        foreach (var name in new[] { "GeneratedOut", "GeneratedModel", "bundled", "covered", "vendored", "SecretKey", "Huge", "LeakedOutside" })
        {
            Assert.Empty(_index.SearchSymbols(_root, name, 10));
        }

        var status = _index.GetStatus(_root);
        // The 13 sample files plus the two .gitignore files; nothing else.
        Assert.Equal(15, status.FileCount);
        Assert.Single(_index.FindDefinitions(_root, "Circle", 10));
        if (!linked)
        {
            // Creating symbolic links needs a privilege on Windows; the other exclusions were still checked.
            return;
        }

        Assert.Empty(_index.GetFileOutline(_root, "linked-dir/Leaked.cs", 10));
        Assert.Empty(_index.GetFileOutline(_root, "linked-file.cs", 10));
    }

    [Fact]
    public async Task MultiRootWorkspace_HasOneIndexPerRoot_AndResultsCarryTheRootName()
    {
        var second = Path.Combine(Path.GetDirectoryName(_root)!, "second");
        SampleProject.Write(second, "lib/Other.cs", "public class OtherThing : IShape { }");
        var workspace = new Workspace { Name = "both" };
        workspace.AddRoot(_root, "app");
        workspace.AddRoot(second, "lib");

        await _index.BuildAsync(_root, force: false);

        // Only the first root is indexed so far: the second one is simply not queried.
        var beforeSecond = await CallAsync("code_references", """{"symbol":"IShape"}""", workspace);
        Assert.Contains("app:src/Shapes/Circle.cs:3  implements IShape", beforeSecond);
        Assert.DoesNotContain("lib:", beforeSecond);

        await _index.BuildAsync(second, force: false);

        var all = await CallAsync("code_references", """{"symbol":"IShape"}""", workspace);
        Assert.Contains("app:src/Shapes/Circle.cs:3  implements IShape", all);
        Assert.Contains("lib:lib/Other.cs:1  implements IShape", all);

        var onlyLib = await CallAsync("code_references", """{"symbol":"IShape","root":"lib"}""", workspace);
        Assert.Equal("lib:lib/Other.cs:1  implements IShape  (in OtherThing)", onlyLib);

        Assert.Equal(
            "lib:lib/Other.cs:1-1  class OtherThing  |  public class OtherThing : IShape",
            await CallAsync("code_file_outline", """{"path":"lib:lib/Other.cs"}""", workspace));

        Assert.NotEqual(
            CodeIndexDatabase.FileNameFor(Path.GetFullPath(_root)),
            CodeIndexDatabase.FileNameFor(Path.GetFullPath(second)));
        Assert.Equal(2, Directory.GetFiles(_host.Get<IAppDataPaths>().IndexDirectory, "*.db").Length);
    }

    [Fact]
    public async Task WithoutAnIndex_ToolsSaySoAndPointAtTheSearchTools()
    {
        var result = await CallAsync("code_search_symbols", """{"query":"Circle"}""");

        Assert.Contains("No code index exists", result);
        Assert.Contains("search_code", result);
    }

    [Fact]
    public async Task Results_AreCappedAtFifty()
    {
        var many = string.Join("\n", Enumerable.Range(0, 80).Select(i => $"public class Widget{i:D2} {{ void Use() {{ Shared(); }} }}"));
        SampleProject.Write(_root, "src/Widgets.cs", many);
        await _index.BuildAsync(_root, force: false);

        var search = await CallAsync("code_search_symbols", """{"query":"Widget"}""");
        var references = await CallAsync("code_references", """{"symbol":"Shared"}""");

        Assert.Equal(50, search.Split('\n').Count(l => l.StartsWith("src/Widgets.cs:", StringComparison.Ordinal)));
        Assert.Contains("first 50 results", search);
        Assert.Equal(50, references.Split('\n').Count(l => l.StartsWith("src/Widgets.cs:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task CodeTools_AreOfferedInEveryBuiltInMode_AndAreReadOnly()
    {
        var modes = _host.Get<IModePolicyService>();
        var broker = _host.Get<IToolBroker>();
        var settings = await _host.Get<ISettingsService>().GetSettingsAsync();
        string[] tools = ["code_search_symbols", "code_definition", "code_references", "code_file_outline", "code_dependents"];

        foreach (var mode in await modes.GetAllModesAsync())
        {
            var offered = broker.GetPermittedTools(mode, settings).Select(t => t.Name).ToHashSet();
            bool canSearch = offered.Contains("search_code");
            foreach (var tool in tools)
            {
                Assert.Equal(canSearch, offered.Contains(tool));
            }
        }

        var ask = await modes.GetModeAsync("ask");
        var askTools = broker.GetPermittedTools(ask!, settings).Select(t => t.Name).ToHashSet();
        Assert.Subset(askTools, tools.ToHashSet());
        Assert.All(tools, t => Assert.True(broker.IsToolConcurrencySafe(t)));
    }

    [Fact]
    public async Task DeletingTheIndex_RemovesItsFiles_AndToolsFallBack()
    {
        await _index.BuildAsync(_root, force: false);
        var directory = _host.Get<IAppDataPaths>().IndexDirectory;
        Assert.Single(Directory.GetFiles(directory, "*.db"));

        Assert.True(await _index.DeleteAsync(_root));

        Assert.Empty(Directory.GetFiles(directory));
        Assert.False(_index.HasIndex(_root));
        Assert.Empty(_index.SearchSymbols(_root, "Circle", 10));
        Assert.False(await _index.DeleteAsync(_root));
    }

    [Fact]
    public async Task IndexFiles_LiveInTheDataDirectory_NeverInTheProject()
    {
        var before = Snapshot(_root);

        await _index.BuildAsync(_root, force: false);

        Assert.Equal(before, Snapshot(_root));
        var directory = _host.Get<IAppDataPaths>().IndexDirectory;
        Assert.False(directory.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.Single(Directory.GetFiles(directory, "*.db"));
    }

    [Fact]
    public async Task CancelledBuild_StopsAndLeavesTheServiceUsable()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _index.BuildAsync(_root, force: false, cancelled.Token));

        var run = await _index.BuildAsync(_root, force: false);
        Assert.Equal(13, run.ProcessedFiles);
        Assert.Equal(CodeIndexStatus.StateReady, _index.GetStatus(_root).State);
    }

    internal static string[] Snapshot(string root) =>
        [.. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(root, p) + (Directory.Exists(p) ? "/" : $" {new FileInfo(p).Length} {File.GetLastWriteTimeUtc(p).Ticks}"))
            .Order(StringComparer.Ordinal)];

    private bool TryCreateLinks(string outside)
    {
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_root, "linked-dir"), outside);
            File.CreateSymbolicLink(Path.Combine(_root, "linked-file.cs"), Path.Combine(outside, "Leaked.cs"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}
