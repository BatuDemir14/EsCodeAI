using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.CodeIndex;
using EsCode.Tests.Agent;
using Microsoft.Data.Sqlite;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// How the workspace graph sits on the per-folder index files: an index written before the graph existed is
/// used as it is, a folder shared by two workspaces has one index, and changing or deleting one root's index
/// never touches another's.
/// </summary>
public sealed class CodeGraphStorageTests : IDisposable
{
    /// <summary>The schema the per-root indexes were created with before the workspace graph (issue #10), verbatim.</summary>
    private const string SchemaOfIssue10 = """
        CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE files(
            id INTEGER PRIMARY KEY,
            path TEXT NOT NULL UNIQUE,
            hash TEXT NOT NULL,
            lang TEXT NOT NULL,
            mtime INTEGER NOT NULL,
            size INTEGER NOT NULL,
            degree INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE symbols(
            id INTEGER PRIMARY KEY,
            file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE,
            name TEXT NOT NULL,
            kind TEXT NOT NULL,
            container TEXT,
            start_line INTEGER NOT NULL,
            end_line INTEGER NOT NULL,
            signature TEXT NOT NULL);
        CREATE INDEX ix_symbols_name ON symbols(name);
        CREATE INDEX ix_symbols_file ON symbols(file_id);
        CREATE TABLE edges(
            id INTEGER PRIMARY KEY,
            file_id INTEGER NOT NULL REFERENCES files(id) ON DELETE CASCADE,
            kind TEXT NOT NULL,
            source TEXT,
            target TEXT NOT NULL,
            target_path TEXT,
            line INTEGER NOT NULL);
        CREATE INDEX ix_edges_target ON edges(target);
        CREATE INDEX ix_edges_file ON edges(file_id);
        CREATE INDEX ix_edges_target_path ON edges(target_path);
        INSERT INTO meta(key, value) VALUES('schema_version', '1');
        INSERT INTO files(id, path, hash, lang, mtime, size) VALUES
            (1, 'src/services/orderService.ts', 'stale-hash-1', 'typescript', 1, 1),
            (2, 'src/models/order.ts', 'stale-hash-2', 'typescript', 1, 1);
        INSERT INTO symbols(file_id, name, kind, container, start_line, end_line, signature) VALUES
            (1, 'OrderService', 'class', NULL, 3, 5, 'export class OrderService'),
            (2, 'Order', 'interface', NULL, 1, 3, 'export interface Order');
        INSERT INTO edges(file_id, kind, source, target, target_path, line) VALUES
            (1, 'imports', NULL, '../models/order', 'src/models/order', 1),
            (1, 'references', 'OrderService', 'Order', NULL, 4);
        """;

    private readonly AgentTestHost _host = new();
    private readonly ICodeIndexService _index;

    public CodeGraphStorageTests()
    {
        _index = _host.Get<ICodeIndexService>();
    }

    public void Dispose() => _host.Dispose();

    private string IndexDirectory => _host.Get<IAppDataPaths>().IndexDirectory;

    private static IEnumerable<string> Ids(CodeGraphResult graph) => graph.Layers.SelectMany(l => l.Nodes).Select(n => n.Id);

    [Fact]
    public async Task IndexWrittenBeforeTheWorkspaceGraph_IsQueriedAsItIs_AndStillUpdatesIncrementally()
    {
        var root = Path.Combine(_host.Workspace, "legacy");
        SampleProject.Write(root, "src/services/orderService.ts", "import { Order } from '../models/order';\n\nexport class OrderService {\n  load(): Order | undefined { return undefined; }\n}\n");
        SampleProject.Write(root, "src/models/order.ts", "export interface Order {\n  id: number;\n}\n");
        var database = new CodeIndexDatabase(_host.Get<IAppDataPaths>(), EsCode.Application.Services.Rules.WorkspacePathGuard.ResolveRealPath(root)!);
        Directory.CreateDirectory(IndexDirectory);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database.DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = SchemaOfIssue10;
            command.ExecuteNonQuery();
        }

        var roots = Workspace.SingleRoot(root).Roots;

        // Nothing is rebuilt or migrated: the old file answers the new query.
        var status = _index.GetStatus(root);
        Assert.True(status.Exists);
        Assert.Equal((2, 2, 2), (status.FileCount, status.SymbolCount, status.EdgeCount));
        var graph = _index.QueryGraph(roots, new CodeGraphQuery("OrderService", Depth: 1));
        Assert.Equal(["legacy:src/models/order.ts", "legacy:src/services/orderService.ts"], Ids(graph).Order());
        Assert.Contains(graph.Edges, e => e.Kind == "imports" && e.To == "legacy:src/models/order.ts");
        Assert.Single(Directory.GetFiles(IndexDirectory, "*.db"));

        // The ordinary incremental build takes it from there (the stored hashes differ, so both files are re-read).
        var run = await _index.BuildAsync(root, force: false);
        Assert.Equal(2, run.ProcessedFiles);
        Assert.Equal(2, _index.QueryGraph(roots, new CodeGraphQuery("OrderService", Depth: 1)).NodeCount);
        Assert.Single(Directory.GetFiles(IndexDirectory, "*.db"));
    }

    [Fact]
    public async Task RootSharedByTwoWorkspaces_HasOneIndex_AndBothWorkspacesSeeIt()
    {
        var shop = GraphSampleWorkspace.WriteTo(_host.Workspace);
        var apiOnly = new Workspace { Name = "api only" };
        apiOnly.AddRoot(shop.Roots[0].Path, "backend");
        foreach (var root in shop.Roots) await _index.BuildAsync(root.Path, force: false);

        // Two folders, two files: the shared folder is not indexed a second time under another name.
        await _index.BuildAsync(apiOnly.Roots[0].Path, force: false);
        Assert.Equal(2, Directory.GetFiles(IndexDirectory, "*.db").Length);

        var inShop = _index.QueryGraph(shop.Roots, new CodeGraphQuery("PaymentDto", Depth: 1));
        var inApiOnly = _index.QueryGraph(apiOnly.Roots, new CodeGraphQuery("PaymentDto", Depth: 1));
        Assert.Contains("mobil:src/screens/CheckoutScreen.tsx", Ids(inShop));
        // The other workspace has no 'mobil' root: its graph stops at its own roots and names them its own way.
        Assert.All(Ids(inApiOnly), id => Assert.StartsWith("backend:", id, StringComparison.Ordinal));
        Assert.DoesNotContain(inApiOnly.Edges, e => e.CrossRoot);

        // The index belongs to the folder: deleting it shows in both workspaces, and one rebuild restores both.
        Assert.True(await _index.DeleteAsync(apiOnly.Roots[0].Path));
        Assert.Equal(["api"], _index.QueryGraph(shop.Roots, new CodeGraphQuery("PaymentDto")).UnindexedRoots);
        Assert.False(_index.QueryGraph(apiOnly.Roots, new CodeGraphQuery("PaymentDto")).Indexed);
        Assert.True(_index.GetStatus(shop.Roots[1].Path).Exists);

        await _index.BuildAsync(shop.Roots[0].Path, force: false);
        Assert.Contains("backend:src/models/paymentDto.ts", Ids(_index.QueryGraph(apiOnly.Roots, new CodeGraphQuery("PaymentDto", Depth: 1))));
    }

    [Fact]
    public async Task ChangingOneRoot_UpdatesTheCrossRootEdges_WithoutReindexingTheOther()
    {
        var shop = GraphSampleWorkspace.WriteTo(_host.Workspace);
        foreach (var root in shop.Roots) await _index.BuildAsync(root.Path, force: false);
        var apiBefore = _index.GetStatus(shop.Roots[0].Path).LastUpdatedUtc;
        var query = new CodeGraphQuery(null, "mobil:src/screens/OrderScreen.tsx", Depth: 1);
        Assert.Contains(_index.QueryGraph(shop.Roots, query).Edges, e => e.CrossRoot && e.To == "api:src/payments/paymentClient.ts");

        // The screen stops importing the other root: only its own file is re-read.
        SampleProject.Write(shop.Roots[1].Path, "src/screens/OrderScreen.tsx", "export function OrderScreen() {\n  return <main>orders</main>;\n}\n");
        var run = await _index.BuildAsync(shop.Roots[1].Path, force: false);

        Assert.Equal(1, run.ProcessedFiles);
        Assert.Empty(_index.QueryGraph(shop.Roots, query).Edges);
        Assert.Equal(apiBefore, _index.GetStatus(shop.Roots[0].Path).LastUpdatedUtc);

        // And a file added to the imported root is found without touching the importer.
        SampleProject.Write(shop.Roots[1].Path, "src/screens/RefundScreen.tsx", "import { refund } from '@shop/api/payments/refund';\n\nexport function RefundScreen() {\n  return <main>{String(refund)}</main>;\n}\n");
        await _index.BuildAsync(shop.Roots[1].Path, force: false);
        var refundQuery = new CodeGraphQuery(null, "mobil:src/screens/RefundScreen.tsx", Depth: 1);
        Assert.Empty(_index.QueryGraph(shop.Roots, refundQuery).Edges);
        SampleProject.Write(shop.Roots[0].Path, "src/payments/refund.ts", "export function refund(): void {}\n");
        await _index.BuildAsync(shop.Roots[0].Path, force: false);
        Assert.Contains(_index.QueryGraph(shop.Roots, refundQuery).Edges, e => e.CrossRoot && e.To == "api:src/payments/refund.ts");
    }

    [Fact]
    public async Task SingleFolder_WorksWithoutAWorkspace()
    {
        SampleProject.WriteTo(_host.Workspace);
        await _index.BuildAsync(_host.Workspace, force: false);
        var roots = Workspace.SingleRoot(_host.Workspace).Roots;

        var graph = _index.QueryGraph(roots, new CodeGraphQuery("ApiClient", Depth: 1));

        var name = roots[0].Name;
        Assert.Contains($"{name}:web/src/api.ts", Ids(graph));
        Assert.Contains($"{name}:web/src/http.ts", Ids(graph));
        Assert.Contains($"{name}:web/src/App.tsx", Ids(graph));
        Assert.DoesNotContain(graph.Edges, e => e.CrossRoot);
        Assert.Equal("ui", Assert.Single(graph.Layers).Id);
    }
}
