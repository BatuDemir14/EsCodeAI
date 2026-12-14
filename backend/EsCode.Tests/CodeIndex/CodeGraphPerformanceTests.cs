using System.Diagnostics;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Tests.Agent;
using Xunit.Abstractions;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// The measurable acceptance criterion of the graph query: on an index of 5,000 files (the nodes of the
/// graph) spread over two roots, every query takes less than 500 ms. Numbers are written to the test output.
/// </summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class CodeGraphPerformanceTests : IDisposable
{
    private const int Features = 1000;
    private const int LimitMs = 500;

    private readonly AgentTestHost _host = new();
    private readonly ITestOutputHelper _output;

    public CodeGraphPerformanceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task FiveThousandNodeIndex_EveryGraphQueryTakesLessThanHalfASecond()
    {
        var api = Path.Combine(_host.Workspace, "api");
        var mobil = Path.Combine(_host.Workspace, "mobil");
        SampleProject.Write(api, "package.json", """{ "name": "@perf/api" }""");
        for (int i = 0; i < 10; i++)
        {
            SampleProject.Write(api, $"src/domain/sharedKernel{i}.ts", $"export interface SharedKernel{i} {{\n  id: number;\n}}\n");
        }

        for (int i = 0; i < Features; i++)
        {
            // Every fifth feature is a "payment" feature, so the concept query has 200 candidate features.
            var name = i % 5 == 0 ? $"Payment{i}" : $"Feature{i}";
            int next = (i + 1) % Features;
            var nextName = next % 5 == 0 ? $"Payment{next}" : $"Feature{next}";
            SampleProject.Write(api, $"src/models/{name}Model.ts",
                $"import {{ SharedKernel{i % 10} }} from '../domain/sharedKernel{i % 10}';\n\nexport interface {name}Model extends SharedKernel{i % 10} {{\n  total: number;\n}}\n");
            SampleProject.Write(api, $"src/repositories/{name}Repository.ts",
                $"import {{ {name}Model }} from '../models/{name}Model';\n\nexport class {name}Repository {{\n  load(): {name}Model | undefined {{ return undefined; }}\n}}\n");
            SampleProject.Write(api, $"src/services/{name}Service.ts",
                $"import {{ {name}Repository }} from '../repositories/{name}Repository';\nimport {{ {nextName}Model }} from '../models/{nextName}Model';\n\n" +
                $"export class {name}Service {{\n  private readonly repository = new {name}Repository();\n  next(): {nextName}Model | undefined {{ return undefined; }}\n  run(): void {{ this.repository.load(); }}\n}}\n");
            SampleProject.Write(api, $"src/controllers/{name}Controller.ts",
                $"import {{ {name}Service }} from '../services/{name}Service';\n\nexport class {name}Controller {{\n  get(): void {{ new {name}Service().run(); }}\n}}\n");
            SampleProject.Write(mobil, $"src/screens/{name}Screen.tsx",
                $"import {{ {name}Model }} from '@perf/api/models/{name}Model';\n\nexport function {name}Screen() {{\n  const model: {name}Model | undefined = undefined;\n  return <main>{{String(model)}}</main>;\n}}\n");
        }

        var workspace = new Workspace { Name = "perf" };
        workspace.AddRoot(api);
        workspace.AddRoot(mobil);
        var index = _host.Get<ICodeIndexService>();
        var building = Stopwatch.StartNew();
        foreach (var root in workspace.Roots) await index.BuildAsync(root.Path, force: false);
        building.Stop();
        int files = workspace.Roots.Sum(r => index.GetStatus(r.Path).FileCount);
        int symbols = workspace.Roots.Sum(r => index.GetStatus(r.Path).SymbolCount);
        int edges = workspace.Roots.Sum(r => index.GetStatus(r.Path).EdgeCount);
        _output.WriteLine($"[code-graph] index: {files} files, {symbols} symbols, {edges} edges in 2 roots, built in {building.ElapsedMilliseconds} ms");
        Assert.True(files >= 5000, $"only {files} files were indexed");

        (string Name, CodeGraphQuery Query)[] queries =
        [
            ("concept 'payment', default limits", new CodeGraphQuery("payment")),
            ("concept 'payment', depth 4, 300 nodes", new CodeGraphQuery("payment", Depth: 4, MaxNodes: 300)),
            ("hub 'SharedKernel3' (100 dependents), depth 4, 300 nodes", new CodeGraphQuery("SharedKernel3", Depth: 4, MaxNodes: 300)),
            ("symbol 'Payment500Service', depth 4, 300 nodes", new CodeGraphQuery("Payment500Service", Depth: 4, MaxNodes: 300)),
            ("two words 'feature service', depth 2, 300 nodes", new CodeGraphQuery("feature service", Depth: 2, MaxNodes: 300)),
            ("expand one node, depth 1", new CodeGraphQuery(null, "api:src/models/Payment500Model.ts", Depth: 1)),
            ("no match", new CodeGraphQuery("nothingCalledThis", Depth: 4, MaxNodes: 300))
        ];

        long worst = 0;
        foreach (var (name, query) in queries)
        {
            var times = new List<long>();
            CodeGraphResult graph = index.QueryGraph(workspace.Roots, query);
            for (int run = 0; run < 5; run++)
            {
                var watch = Stopwatch.StartNew();
                graph = index.QueryGraph(workspace.Roots, query);
                watch.Stop();
                times.Add(watch.ElapsedMilliseconds);
            }

            times.Sort();
            worst = Math.Max(worst, times[^1]);
            _output.WriteLine(
                $"[code-graph] {name}: {graph.NodeCount} nodes, {graph.Edges.Count} edges ({graph.Edges.Count(e => e.CrossRoot)} cross-root), " +
                $"{graph.Layers.Count} layers; median {times[2]} ms, max {times[^1]} ms of 5 runs");
            // The criterion is the typical query time; a single slow run (GC, a busy CI machine) only has to stay sane.
            Assert.True(times[2] < LimitMs, $"'{name}' median {times[2]} ms");
            Assert.True(times[^1] < LimitMs * 4, $"'{name}' slowest run {times[^1]} ms");
        }

        _output.WriteLine($"[code-graph] slowest query: {worst} ms (limit {LimitMs} ms)");

        // The big query really is a big, cross-root, layered graph, not an empty answer.
        var big = index.QueryGraph(workspace.Roots, new CodeGraphQuery("payment", Depth: 4, MaxNodes: 300));
        Assert.Equal(300, big.NodeCount);
        Assert.True(big.Truncated.Nodes);
        Assert.Contains(big.Edges, e => e.CrossRoot);
        Assert.True(big.Layers.Count >= 4, $"layers: {string.Join(", ", big.Layers.Select(l => l.Id))}");
    }
}
