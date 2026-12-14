using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Tests.Agent;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// The sub-graph query over a two-root workspace: edges between the roots, layers, the depth and node
/// limits, directions, text matching and the fixed order of the result.
/// </summary>
public sealed class CodeGraphQueryTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private readonly ICodeIndexService _index;
    private readonly Workspace _workspace;

    public CodeGraphQueryTests()
    {
        _index = _host.Get<ICodeIndexService>();
        _workspace = GraphSampleWorkspace.WriteTo(_host.Workspace);
        foreach (var root in _workspace.Roots) _index.BuildAsync(root.Path, force: false).GetAwaiter().GetResult();
    }

    public void Dispose() => _host.Dispose();

    private CodeGraphResult Query(string text, int depth = 2, int maxNodes = 60, string direction = "both") =>
        _index.QueryGraph(_workspace.Roots, new CodeGraphQuery(text, null, depth, maxNodes, direction));

    private CodeGraphResult From(string nodeId, int depth, string direction = "both") =>
        _index.QueryGraph(_workspace.Roots, new CodeGraphQuery(null, nodeId, depth, 60, direction));

    private static IEnumerable<CodeGraphNode> Nodes(CodeGraphResult graph) => graph.Layers.SelectMany(l => l.Nodes);

    private static string LayerOf(CodeGraphResult graph, string nodeId) =>
        graph.Layers.Single(l => l.Nodes.Any(n => n.Id == nodeId)).Id;

    [Fact]
    public void TwoRoots_CrossRootImportEdgesAreInTheGraph_AndMarked()
    {
        var graph = Query("CheckoutScreen", depth: 1);

        // A package import: '@shop/api' is the package.json name of the other root; its entry is src/index.ts.
        var package = Assert.Single(graph.Edges, e => e.Kind == "imports" && e.To == "api:src/index.ts");
        Assert.Equal("mobil:src/screens/CheckoutScreen.tsx", package.From);
        Assert.Equal("@shop/api", package.Target);
        Assert.True(package.CrossRoot);

        // A relative import that leaves the root: resolved against the other root's folder.
        var relative = Assert.Single(graph.Edges, e => e.Kind == "imports" && e.To == "api:src/models/paymentDto.ts" && e.From.StartsWith("mobil:", StringComparison.Ordinal));
        Assert.Equal("../../../api/src/models/paymentDto", relative.Target);
        Assert.True(relative.CrossRoot);
        Assert.Equal(2, relative.Line);

        // A name used in one root and declared only in the other.
        Assert.Contains(graph.Edges, e => e.From == "mobil:src/screens/CheckoutScreen.tsx" && e.To == "api:src/payments/paymentClient.ts" && e.Target == "PaymentClient" && e.CrossRoot);
        Assert.True(graph.LayersInferred);
        Assert.True(graph.Indexed);
        Assert.Empty(graph.UnindexedRoots);
    }

    [Fact]
    public void PackageSubPathImport_AndCSharpTypeName_ResolveAcrossRoots()
    {
        var order = Query("OrderScreen", depth: 1);
        var subPath = Assert.Single(order.Edges, e => e.Kind == "imports");
        Assert.Equal(("mobil:src/screens/OrderScreen.tsx", "api:src/payments/paymentClient.ts", true), (subPath.From, subPath.To, subPath.CrossRoot));

        var contract = Query("OrderContract", depth: 1);
        var typeName = Assert.Single(contract.Edges);
        Assert.Equal(("mobil:Models/OrderView.cs", "api:Contracts/OrderContract.cs", "references", true), (typeName.From, typeName.To, typeName.Kind, typeName.CrossRoot));
    }

    [Fact]
    public void Dependents_SeenFromTheImportedRoot_IncludeTheOtherRoot()
    {
        var graph = Query("PaymentDto", depth: 1, direction: CodeGraphQuery.DirectionDependents);

        var users = graph.Edges.Where(e => e.To == "api:src/models/paymentDto.ts").Select(e => e.From).Distinct().ToList();
        Assert.Contains("mobil:src/screens/CheckoutScreen.tsx", users);
        Assert.Contains("api:src/services/paymentService.ts", users);
        Assert.Contains("api:src/repositories/paymentRepository.ts", users);
        Assert.All(graph.Edges.Where(e => e.From.StartsWith("mobil:", StringComparison.Ordinal)), e => Assert.True(e.CrossRoot));
        Assert.All(graph.Edges.Where(e => e.From.StartsWith("api:", StringComparison.Ordinal)), e => Assert.False(e.CrossRoot));
    }

    [Fact]
    public void Payment_IsGroupedIntoLayers_InTheFixedOrder()
    {
        var graph = Query("payment", depth: 2);

        Assert.Equal(["ui", "api", "application", "domain", "infrastructure", "tests"], graph.Layers.Select(l => l.Id));
        Assert.Equal(["UI", "API", "Application", "Domain", "Infrastructure", "Tests"], graph.Layers.Select(l => l.Label));
        Assert.Equal("api", LayerOf(graph, "api:src/controllers/paymentController.ts"));
        Assert.Equal("application", LayerOf(graph, "api:src/services/paymentService.ts"));
        Assert.Equal("domain", LayerOf(graph, "api:src/models/paymentDto.ts"));
        Assert.Equal("infrastructure", LayerOf(graph, "api:src/repositories/paymentRepository.ts"));
        Assert.Equal("tests", LayerOf(graph, "api:src/controllers/paymentController.test.ts"));
        Assert.Equal("ui", LayerOf(graph, "mobil:src/screens/CheckoutScreen.tsx"));
        // No rule inside the root matches the entry file: the root name decides.
        Assert.Equal("api", LayerOf(graph, "api:src/index.ts"));

        var service = Nodes(graph).Single(n => n.Id == "api:src/services/paymentService.ts");
        Assert.Equal(("api", "src/services/paymentService.ts", "PaymentService", "class", 4, 0, true, "directory services"),
            (service.Root, service.Path, service.Symbol, service.Kind, service.Line, service.Depth, service.Seed, service.LayerRule));
        Assert.Contains(graph.Edges, e => e.From == "api:src/controllers/paymentController.ts" && e.To == "api:src/services/paymentService.ts" && e.Kind == "imports" && !e.CrossRoot);
    }

    [Fact]
    public void Depth_LimitsHowFarTheWalkGoes()
    {
        // controller -> service -> repository -> dto: one step per level.
        var one = From("api:src/controllers/paymentController.ts", 1, CodeGraphQuery.DirectionDependencies);
        Assert.Equal(["api:src/controllers/paymentController.ts", "api:src/services/paymentService.ts"], Nodes(one).OrderBy(n => n.Depth).Select(n => n.Id));
        Assert.True(one.Truncated.Depth);
        Assert.False(one.Truncated.Nodes);

        var two = From("api:src/controllers/paymentController.ts", 2, CodeGraphQuery.DirectionDependencies);
        Assert.Equal(4, two.NodeCount);
        Assert.Equal(2, Nodes(two).Single(n => n.Id == "api:src/repositories/paymentRepository.ts").Depth);
        Assert.Equal(2, Nodes(two).Single(n => n.Id == "api:src/models/paymentDto.ts").Depth);
        // Edges among the files of the last level are part of the result too.
        Assert.Contains(two.Edges, e => e.From == "api:src/repositories/paymentRepository.ts" && e.To == "api:src/models/paymentDto.ts");

        var deep = From("api:src/controllers/paymentController.ts", 4, CodeGraphQuery.DirectionDependencies);
        Assert.Equal(4, deep.NodeCount);
        Assert.False(deep.Truncated.Depth);
        Assert.False(deep.Truncated.Any);
    }

    [Fact]
    public void DepthAndNodeCount_AreClamped()
    {
        var huge = Query("payment", depth: 99, maxNodes: 100_000);
        Assert.Equal(CodeGraphQuery.MaxDepth, huge.Depth);
        Assert.Equal(CodeGraphQuery.MaxNodesLimit, huge.MaxNodes);

        var tiny = Query("payment", depth: -3, maxNodes: 0);
        Assert.Equal(1, tiny.Depth);
        Assert.Equal(1, tiny.MaxNodes);
        Assert.Equal(1, tiny.NodeCount);
    }

    [Fact]
    public void NodeLimit_CutsTheGraph_AndSaysSo()
    {
        var graph = Query("PaymentDto", depth: 2, maxNodes: 3);

        Assert.Equal(3, graph.NodeCount);
        Assert.True(graph.Truncated.Nodes);
        var ids = Nodes(graph).Select(n => n.Id).ToHashSet();
        Assert.All(graph.Edges, e =>
        {
            Assert.Contains(e.From, ids);
            Assert.Contains(e.To, ids);
        });

        var whole = Query("PaymentDto", depth: 2, maxNodes: 60);
        Assert.False(whole.Truncated.Nodes);
        Assert.True(whole.NodeCount > 3);
    }

    [Fact]
    public async Task Seeds_AreCapped_AndTheResultSaysWhenMoreMatched()
    {
        for (int i = 0; i < 12; i++)
        {
            SampleProject.Write(_workspace.Roots[0].Path, $"src/widgets/widget{i}.ts", $"export class Widget{i} {{}}\n");
        }

        await _index.BuildAsync(_workspace.Roots[0].Path, force: false);

        var graph = Query("Widget", depth: 1);

        Assert.Equal(CodeGraphQuery.MaxSeeds, Nodes(graph).Count(n => n.Seed));
        Assert.True(graph.Truncated.Seeds);
        Assert.False(Query("PaymentController", depth: 1).Truncated.Seeds);
    }

    [Fact]
    public void Direction_Dependencies_FollowsOnlyOutgoingEdges()
    {
        var graph = Query("PaymentService", depth: 1, direction: CodeGraphQuery.DirectionDependencies);

        var ids = Nodes(graph).Select(n => n.Id).ToList();
        Assert.Contains("api:src/repositories/paymentRepository.ts", ids);
        Assert.Contains("api:src/models/paymentDto.ts", ids);
        Assert.DoesNotContain("api:src/controllers/paymentController.ts", ids);

        var dependents = Query("PaymentService", depth: 1, direction: CodeGraphQuery.DirectionDependents);
        Assert.Equal(["api:src/controllers/paymentController.ts", "api:src/services/paymentService.ts"], Nodes(dependents).Select(n => n.Id).Order());
    }

    [Theory]
    [InlineData("ödeme")]
    [InlineData("ÖDEME")]
    [InlineData("Ödeme")]
    [InlineData("ödeme sistemi")]
    public void TurkishWords_MatchAsTyped_WhateverTheirCase(string text)
    {
        var graph = Query(text, depth: 1);

        var node = Assert.Single(Nodes(graph));
        Assert.Equal("mobil:src/odeme/odemeEkrani.tsx", node.Id);
        Assert.True(node.Seed);
        Assert.Equal("ÖdemeServisi", node.Symbol);
    }

    [Fact]
    public void Text_MatchesFilePaths_AndSeveralWordsNarrow()
    {
        // 'odeme' is only in the path (the symbols are spelled with 'ö').
        Assert.Equal("mobil:src/odeme/odemeEkrani.tsx", Assert.Single(Nodes(Query("odeme", depth: 1))).Id);

        var narrowed = Query("payment repository", depth: 1, direction: CodeGraphQuery.DirectionDependencies);
        Assert.Equal("api:src/repositories/paymentRepository.ts", Assert.Single(Nodes(narrowed), n => n.Seed).Id);

        Assert.Empty(Query("nothingCalledThis").Layers);
        Assert.Empty(Query("  ").Layers);
        Assert.Empty(Query("%").Layers);
        Assert.Empty(Query("_").Layers);
    }

    [Fact]
    public void NodeId_StartsFromOneFile_ForExpandingANode()
    {
        var graph = _index.QueryGraph(_workspace.Roots, new CodeGraphQuery(null, "api:src/services/paymentService.ts", Depth: 1));

        Assert.Equal("api:src/services/paymentService.ts", graph.Query);
        Assert.Equal("api:src/services/paymentService.ts", Assert.Single(Nodes(graph), n => n.Seed).Id);
        Assert.Contains(Nodes(graph), n => n.Id == "api:src/controllers/paymentController.ts");
        Assert.Contains(Nodes(graph), n => n.Id == "api:src/repositories/paymentRepository.ts");
        Assert.Empty(_index.QueryGraph(_workspace.Roots, new CodeGraphQuery(null, "api:src/missing.ts")).Layers);
    }

    [Fact]
    public void SameIndexAndQuery_GiveTheSameBytes()
    {
        var first = JsonSerializer.Serialize(Query("payment"));
        var second = JsonSerializer.Serialize(Query("payment"));

        Assert.Equal(first, second);
        var graph = Query("payment");
        Assert.Equal(graph.Edges.OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).ThenBy(e => e.Kind, StringComparer.Ordinal), graph.Edges);
    }

    [Fact]
    public async Task NamesAreMatchedWithinALanguageFamily_AndAmbiguousNamesAreDropped()
    {
        var root = _workspace.Roots[0].Path;
        // The same name declared in C# must not attract the TypeScript users of PaymentDto.
        SampleProject.Write(root, "Contracts/PaymentDto.cs", "namespace Shop.Contracts;\npublic sealed record PaymentDto(int Amount);\n");
        // 'Options' is declared in four files: no telling which one a use means.
        for (int i = 0; i < 4; i++) SampleProject.Write(root, $"src/options/options{i}.ts", "export interface Options { id: number; }\n");
        SampleProject.Write(root, "src/options/user.ts", "export function configure(options: Options): void {}\n");
        await _index.BuildAsync(root, force: false);

        var csharp = _index.QueryGraph(_workspace.Roots, new CodeGraphQuery(null, "api:Contracts/PaymentDto.cs", Depth: 1));
        Assert.Single(Nodes(csharp));
        Assert.Empty(csharp.Edges);

        var user = _index.QueryGraph(_workspace.Roots, new CodeGraphQuery(null, "api:src/options/user.ts", Depth: 1));
        Assert.Single(Nodes(user));
    }

    [Fact]
    public async Task RootsWithoutAnIndex_AreListed_AndAWorkspaceWithoutAnyIsNotIndexed()
    {
        await _index.DeleteAsync(_workspace.Roots[1].Path);

        var partial = Query("payment");
        Assert.True(partial.Indexed);
        Assert.Equal(["mobil"], partial.UnindexedRoots);
        Assert.All(Nodes(partial), n => Assert.Equal("api", n.Root));

        await _index.DeleteAsync(_workspace.Roots[0].Path);
        var none = Query("payment");
        Assert.False(none.Indexed);
        Assert.Equal(["api", "mobil"], none.UnindexedRoots);
        Assert.Empty(none.Layers);
    }
}
