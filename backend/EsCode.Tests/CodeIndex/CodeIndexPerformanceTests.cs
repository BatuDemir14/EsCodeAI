using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Tests.Agent;
using Xunit.Abstractions;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// The measurable acceptance criteria, run inside the test host: this repository is indexed (read-only; the
/// index goes to the host's temp data directory) and a generated 500-file project is timed. Numbers are
/// written to the test output.
/// </summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class CodeIndexPerformanceTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private readonly ITestOutputHelper _output;

    public CodeIndexPerformanceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task ThisRepository_IsIndexedInUnderSixtySeconds_AndReferencesOfIToolBrokerAreItsRealUses()
    {
        var repository = RepositoryRoot();
        var index = _host.Get<ICodeIndexService>();

        var watch = Stopwatch.StartNew();
        var run = await index.BuildAsync(repository, force: false);
        watch.Stop();
        var status = index.GetStatus(repository);
        _output.WriteLine(
            $"[code-index] this repository: {run.ScannedFiles} files, {status.SymbolCount} symbols, {status.EdgeCount} edges, " +
            $"full index in {watch.ElapsedMilliseconds} ms");

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"indexing took {watch.Elapsed}");
        Assert.True(run.ScannedFiles > 300, $"only {run.ScannedFiles} files were found");
        Assert.Null(status.Warning);

        var references = index.FindReferences(repository, "IToolBroker", 50);
        foreach (var reference in references)
        {
            _output.WriteLine($"[code-index] IToolBroker: {reference.Path}:{reference.Line} {reference.Kind} (in {reference.FromSymbol})");
        }

        // Every reported place really names IToolBroker on that line of the file.
        Assert.NotEmpty(references);
        Assert.All(references, r =>
        {
            var line = File.ReadLines(Path.Combine(repository, r.Path.Replace('/', Path.DirectorySeparatorChar))).ElementAt(r.Line - 1);
            Assert.Contains("IToolBroker", line);
        });
        Assert.Contains(references, r => r.Path == "backend/EsCode.Infrastructure/Tools/DefaultDenyToolBroker.cs" && r.Kind == "implements");
        Assert.Contains(references, r => r.Path == "backend/EsCode.Application/Services/Agent/ToolLoopRunner.cs" && r.Kind == "references");
        Assert.Contains(references, r => r.Path == "backend/EsCode.Infrastructure/DependencyInjection.cs");

        var definition = Assert.Single(index.FindDefinitions(repository, "IToolBroker", 10));
        Assert.Equal("backend/EsCode.Application/Interfaces/IToolBroker.cs", definition.Path);

        var second = Stopwatch.StartNew();
        var unchanged = await index.BuildAsync(repository, force: false);
        _output.WriteLine($"[code-index] this repository: incremental run with no changes in {second.ElapsedMilliseconds} ms, {unchanged.ProcessedFiles} files reprocessed");
        Assert.Equal(0, unchanged.ProcessedFiles);
    }

    [Fact]
    public async Task GeneratedProjectOfFiveHundredFiles_FullIndexTimeIsReported()
    {
        var root = _host.Workspace;
        for (int i = 0; i < 500; i++)
        {
            var (path, content) = (i % 4) switch
            {
                0 => ($"src/cs/Service{i}.cs", CSharpFile(i)),
                1 => ($"src/ts/module{i}.ts", TypeScriptFile(i)),
                2 => ($"src/js/script{i}.js", JavaScriptFile(i)),
                _ => ($"src/py/module{i}.py", PythonFile(i))
            };
            SampleProject.Write(root, path, content);
        }

        var index = _host.Get<ICodeIndexService>();
        var watch = Stopwatch.StartNew();
        var run = await index.BuildAsync(root, force: false);
        watch.Stop();
        var status = index.GetStatus(root);
        _output.WriteLine(
            $"[code-index] generated project: {run.ProcessedFiles} files, {status.SymbolCount} symbols, {status.EdgeCount} edges, " +
            $"full index in {watch.ElapsedMilliseconds} ms");

        Assert.Equal(500, run.ProcessedFiles);
        Assert.True(status.SymbolCount >= 500 * 5);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"indexing took {watch.Elapsed}");

        SampleProject.Write(root, "src/cs/Service0.cs", CSharpFile(0) + "\n// changed\n");
        var incremental = Stopwatch.StartNew();
        var changed = await index.BuildAsync(root, force: false);
        _output.WriteLine($"[code-index] generated project: incremental run after one change in {incremental.ElapsedMilliseconds} ms");
        Assert.Equal(1, changed.ProcessedFiles);
    }

    private static string RepositoryRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", ".."));

    private static string CSharpFile(int i)
    {
        var sb = new StringBuilder($"using System;\nnamespace Generated;\npublic interface IService{i} {{ int Run{i}(int x); }}\npublic sealed class Service{i} : IService{i}\n{{\n");
        for (int m = 0; m < 12; m++)
        {
            sb.Append($"    public int Method{m}(int x) {{ return Helper{(i + 4) % 500}.Compute(x) + {m}; }}\n");
        }

        sb.Append($"    public int Run{i}(int x) => Method0(x);\n}}\npublic static class Helper{i} {{ public static int Compute(int x) => x * 2; }}\n");
        return sb.ToString();
    }

    private static string TypeScriptFile(int i)
    {
        var sb = new StringBuilder($"import {{ value{(i + 4) % 500} }} from './module{(i + 4) % 500}';\nexport interface Shape{i} {{ id: number; }}\nexport const value{i} = {i};\nexport class Model{i} implements Shape{i} {{\n  id = {i};\n");
        for (int m = 0; m < 12; m++)
        {
            sb.Append($"  method{m}(x: number): number {{ return compute{i}(x) + {m}; }}\n");
        }

        sb.Append($"}}\nexport function compute{i}(x: number): number {{ return x * value{(i + 4) % 500}; }}\n");
        return sb.ToString();
    }

    private static string JavaScriptFile(int i)
    {
        var sb = new StringBuilder($"const other = require('./script{(i + 4) % 500}');\nclass Job{i} {{\n");
        for (int m = 0; m < 12; m++)
        {
            sb.Append($"  step{m}(x) {{ return helper{i}(x) + {m}; }}\n");
        }

        sb.Append($"}}\nfunction helper{i}(x) {{ return x * 2; }}\nmodule.exports = {{ Job{i}, helper{i} }};\n");
        return sb.ToString();
    }

    private static string PythonFile(int i)
    {
        var sb = new StringBuilder($"from .module{(i + 4) % 500} import helper{(i + 4) % 500}\n\n\nclass Task{i}:\n");
        for (int m = 0; m < 12; m++)
        {
            sb.Append($"    def step{m}(self, x):\n        return helper{i}(x) + {m}\n\n");
        }

        sb.Append($"\ndef helper{i}(x):\n    return x * 2\n");
        return sb.ToString();
    }
}
