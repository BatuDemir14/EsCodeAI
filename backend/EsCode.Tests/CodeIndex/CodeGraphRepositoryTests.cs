using System.Diagnostics;
using System.Runtime.CompilerServices;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Tests.Agent;
using Xunit.Abstractions;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// The graph query on this repository (indexed read-only into the test host's temp data directory): the
/// acceptance example "ToolBroker". What the query returns is written to the test output.
/// </summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class CodeGraphRepositoryTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private readonly ITestOutputHelper _output;

    public CodeGraphRepositoryTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task ToolBroker_IsGroupedIntoTheLayersItsFilesBelongTo()
    {
        var repository = RepositoryRoot();
        var index = _host.Get<ICodeIndexService>();
        await index.BuildAsync(repository, force: false);
        var roots = Workspace.SingleRoot(repository).Roots;
        var root = roots[0].Name;

        var query = new CodeGraphQuery("ToolBroker", Depth: 2, MaxNodes: 80);
        // The first query of a fresh index also pays for JIT compilation and opening the database; time a warm one.
        index.QueryGraph(roots, query);
        var watch = Stopwatch.StartNew();
        var graph = index.QueryGraph(roots, query);
        watch.Stop();
        Report("ToolBroker", graph, watch.ElapsedMilliseconds);

        Assert.True(watch.ElapsedMilliseconds < 500, $"the query took {watch.ElapsedMilliseconds} ms");
        string LayerOf(string path) => graph.Layers.Single(l => l.Nodes.Any(n => n.Path == path)).Id;
        Assert.Equal("application", LayerOf("backend/EsCode.Application/Interfaces/IToolBroker.cs"));
        Assert.Equal("infrastructure", LayerOf("backend/EsCode.Infrastructure/Tools/DefaultDenyToolBroker.cs"));
        Assert.Equal("application", LayerOf("backend/EsCode.Application/Services/Agent/ToolLoopRunner.cs"));
        Assert.Equal("infrastructure", LayerOf("backend/EsCode.Infrastructure/DependencyInjection.cs"));
        Assert.Contains(graph.Layers.Single(l => l.Id == "api").Nodes, n => n.Path.StartsWith("backend/EsCode.Api/Controllers/", StringComparison.Ordinal));
        Assert.Contains(graph.Layers.Single(l => l.Id == "tests").Nodes, n => n.Path.StartsWith("backend/EsCode.Tests/", StringComparison.Ordinal));
        Assert.Contains(graph.Edges, e =>
            e.From == $"{root}:backend/EsCode.Infrastructure/Tools/DefaultDenyToolBroker.cs" &&
            e.To == $"{root}:backend/EsCode.Application/Interfaces/IToolBroker.cs" &&
            e.Kind == "implements");

        // Every file is in the layer its project folder says, and nowhere else.
        Assert.All(graph.Layers.SelectMany(l => l.Nodes.Select(n => (Layer: l.Id, n.Path))), n =>
        {
            var expected = n.Path.StartsWith("backend/EsCode.Tests/", StringComparison.Ordinal) ? "tests"
                : n.Path.StartsWith("backend/EsCode.Api/", StringComparison.Ordinal) ? "api"
                : n.Path.StartsWith("backend/EsCode.Application/", StringComparison.Ordinal) ? "application"
                : n.Path.StartsWith("backend/EsCode.Domain/", StringComparison.Ordinal) ? "domain"
                : n.Path.StartsWith("backend/EsCode.Infrastructure/", StringComparison.Ordinal) ? "infrastructure"
                : n.Path.StartsWith("desktop/", StringComparison.Ordinal) ? (n.Path.Contains(".test.", StringComparison.Ordinal) ? "tests" : "ui")
                : "other";
            Assert.Equal(expected, n.Layer);
        });

        // No desktop file declares, imports or uses a ToolBroker symbol (the only mention is prose in a settings
        // screen), and the C# and TypeScript sides meet over HTTP, not through code: the graph has no UI layer here.
        Assert.DoesNotContain(graph.Layers, l => l.Id == "ui");
    }

    [Fact]
    public async Task DesktopSymbol_IsGroupedIntoTheUiLayer()
    {
        var repository = RepositoryRoot();
        var index = _host.Get<ICodeIndexService>();
        await index.BuildAsync(repository, force: false);
        var roots = Workspace.SingleRoot(repository).Roots;

        var watch = Stopwatch.StartNew();
        var graph = index.QueryGraph(roots, new CodeGraphQuery("ToolCallCard", Depth: 2, MaxNodes: 80));
        watch.Stop();
        Report("ToolCallCard", graph, watch.ElapsedMilliseconds);

        var ui = graph.Layers.Single(l => l.Id == "ui");
        var card = ui.Nodes.Single(n => n.Path == "desktop/src/features/chat/components/ToolCallCard.tsx");
        Assert.Equal(("directory desktop", true), (card.LayerRule, card.Seed));
        Assert.Contains(ui.Nodes, n => n.Path == "desktop/src/features/chat/components/WorkTrace.tsx");
        Assert.Contains(graph.Layers.Single(l => l.Id == "tests").Nodes, n => n.Path == "desktop/src/features/chat/components/ToolCallCard.test.tsx");
        Assert.DoesNotContain(graph.Layers.SelectMany(l => l.Nodes), n => n.Path.StartsWith("backend/", StringComparison.Ordinal));
    }

    private void Report(string query, CodeGraphResult graph, long elapsedMs)
    {
        _output.WriteLine(
            $"[code-graph] this repository, '{query}': {graph.NodeCount} nodes, {graph.Edges.Count} edges in {elapsedMs} ms; " +
            $"layers: {string.Join(", ", graph.Layers.Select(l => $"{l.Label} {l.Nodes.Count}"))}; truncated: nodes={graph.Truncated.Nodes} depth={graph.Truncated.Depth} seeds={graph.Truncated.Seeds}");
        foreach (var layer in graph.Layers)
        {
            foreach (var node in layer.Nodes.Where(n => n.Depth == 0))
            {
                _output.WriteLine($"[code-graph]   {layer.Label}: {node.Path}  {node.Kind} {node.Symbol}  ({node.LayerRule})");
            }
        }
    }

    private static string RepositoryRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", ".."));
}
