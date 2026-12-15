using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.CodeIndex.Ask;
using EsCode.Domain.Entities;
using EsCode.Tests.Agent;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// The grounded context of a graph question: what the depth puts in, secret files listed without content,
/// redaction of snippets, and the caps on files, snippets and characters.
/// </summary>
public sealed class CodeGraphAskContextTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private readonly CodeGraphAskContextBuilder _builder;

    public CodeGraphAskContextTests() => _builder = new CodeGraphAskContextBuilder(_host.Get<IWorkspaceService>());

    public void Dispose() => _host.Dispose();

    private List<WorkspaceRoot> SingleRoot() => [new WorkspaceRoot { Name = "ws", Path = _host.Workspace }];

    private static CodeGraphNode Node(string path, int depth = 0, int line = 1, string? symbol = null) =>
        new("ws:" + path, "ws", path, symbol, symbol is null ? "file" : "class", line, depth, depth == 0, "test");

    private static CodeGraphResult Graph(IEnumerable<CodeGraphNode> nodes, IEnumerable<CodeGraphEdge>? edges = null) =>
        new("q", true, [], [new CodeGraphLayer("other", "Other", nodes.ToList())], (edges ?? []).ToList(),
            new CodeGraphTruncation(false, false, false), 2, 60);

    [Fact]
    public async Task Depth_ControlsWhichFilesAndEdgesReachTheContext()
    {
        var index = _host.Get<ICodeIndexService>();
        var workspace = GraphSampleWorkspace.WriteTo(_host.Workspace);
        foreach (var root in workspace.Roots) await index.BuildAsync(root.Path, force: false);

        var shallow = index.QueryGraph(workspace.Roots, new CodeGraphQuery(null, "api:src/controllers/paymentController.ts", 1, 60, "dependencies"));
        var deep = index.QueryGraph(workspace.Roots, new CodeGraphQuery(null, "api:src/controllers/paymentController.ts", 2, 60, "dependencies"));

        var one = await _builder.BuildAsync(shallow, workspace.Roots, null);
        var two = await _builder.BuildAsync(deep, workspace.Roots, null);

        Assert.Contains("api:src/services/paymentService.ts", one.Text);
        Assert.DoesNotContain("api:src/repositories/paymentRepository.ts", one.Text);
        Assert.Contains("api:src/repositories/paymentRepository.ts", two.Text);

        // Edges carry the file:line where the link occurs, and handles map back to node ids.
        Assert.Contains("@ src/controllers/paymentController.ts:", one.Text);
        Assert.Equal("api:src/controllers/paymentController.ts", one.Handles["N1"]);
        Assert.True(one.EdgeCount >= 1);

        // The starting point's source is quoted with line numbers.
        var snippet = Assert.Single(one.Snippets, s => s.NodeId == "api:src/controllers/paymentController.ts");
        Assert.Contains("class PaymentController", snippet.Text);
        Assert.Contains("| ", snippet.Text);
    }

    [Fact]
    public async Task SecretFiles_AreListedByPathOnly_AndNeverQuoted()
    {
        _host.WriteFile(".env", "OPENAI_API_KEY=sk-live-should-never-leave-1234567890");
        _host.WriteFile("config/secrets.json", "{ \"token\": \"super-secret-token-value\" }");
        _host.WriteFile("keys/server.pem", "-----BEGIN PRIVATE KEY-----\nabc\n-----END PRIVATE KEY-----");
        _host.WriteFile("src/app.ts", "import './config';\nexport class App {}\n");
        var graph = Graph([Node("src/app.ts", symbol: "App"), Node(".env", 1), Node("config/secrets.json", 1), Node("keys/server.pem", 1)]);

        var context = await _builder.BuildAsync(graph, SingleRoot(), null);

        Assert.DoesNotContain("sk-live-should-never-leave", context.Text);
        Assert.DoesNotContain("super-secret-token-value", context.Text);
        Assert.DoesNotContain("BEGIN PRIVATE KEY", context.Text);
        Assert.Equal(3, context.SkippedSecretFiles.Count);
        Assert.Single(context.Snippets);
        Assert.Contains("gizli dosya: içerik gönderilmedi", context.Text);
    }

    [Fact]
    public async Task IgnoredDirectories_AreTreatedAsSecret()
    {
        _host.WriteFile("generated/client.ts", "export const key = 1;\n");
        var graph = Graph([Node("generated/client.ts")]);

        var context = await _builder.BuildAsync(graph, SingleRoot(), ["generated"]);

        Assert.Empty(context.Snippets);
        Assert.Single(context.SkippedSecretFiles);
    }

    [Fact]
    public async Task Snippets_AreRedacted()
    {
        _host.WriteFile("src/client.ts", "export class Client {\n  apiKey = \"sk-ant-api03-abcdefghijklmnopqrstuvwxyz0123456789\";\n}\n");
        var graph = Graph([Node("src/client.ts", symbol: "Client")]);

        var context = await _builder.BuildAsync(graph, SingleRoot(), null);

        Assert.DoesNotContain("sk-ant-api03-abcdefghijklmnopqrstuvwxyz0123456789", context.Text);
        Assert.Contains("[REDACTED]", context.Text);
    }

    [Fact]
    public async Task Caps_LimitFilesSnippetsAndCharacters()
    {
        var longLine = new string('x', 1000);
        var nodes = new List<CodeGraphNode>();
        for (int i = 0; i < 70; i++)
        {
            var path = $"src/f{i:00}.ts";
            _host.WriteFile(path, string.Join("\n", Enumerable.Range(0, 200).Select(n => $"const v{n} = '{longLine}';")));
            nodes.Add(Node(path, depth: i == 0 ? 0 : 1, line: 50));
        }

        var context = await _builder.BuildAsync(Graph(nodes), SingleRoot(), null);

        Assert.Equal(CodeGraphAskLimits.MaxPromptNodes, context.NodeIds.Count);
        Assert.True(context.Snippets.Count <= CodeGraphAskLimits.MaxSnippetFiles);
        Assert.All(context.Snippets, s =>
        {
            Assert.True(s.Text.Length <= CodeGraphAskLimits.MaxSnippetChars);
            Assert.True(s.EndLine - s.StartLine + 1 <= CodeGraphAskLimits.MaxSnippetLines);
            Assert.True(s.StartLine >= 50 - CodeGraphAskLimits.SnippetLinesBefore);
        });
        Assert.True(context.Snippets.Sum(s => s.Text.Length) <= CodeGraphAskLimits.MaxTotalSnippetChars);
        Assert.DoesNotContain(longLine, context.Text);
        Assert.True(context.Truncated);
    }

    [Fact]
    public async Task MissingFiles_AreSkippedWithoutFailing()
    {
        var graph = Graph([Node("src/gone.ts", symbol: "Gone")]);

        var context = await _builder.BuildAsync(graph, SingleRoot(), null);

        Assert.Empty(context.Snippets);
        Assert.Contains("ws:src/gone.ts", context.Text);
    }
}
