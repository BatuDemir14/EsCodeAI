using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Enums;
using EsCode.Tests.Agent;
using EsCode.Tests.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// The graph over HTTP on the in-memory host: the query endpoint for a stored two-root workspace and for a
/// plain folder, and a chat turn in which a scripted model answers the "ödeme" question with <c>code_graph</c>.
/// </summary>
public sealed class CodeGraphApiTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly EsCodeApiFactory _factory;
    private readonly string _parent;
    private readonly string[] _paths;

    public CodeGraphApiTests(EsCodeApiFactory factory)
    {
        _factory = factory;
        _parent = Path.Combine(Path.GetTempPath(), "EsCodeGraphApi_" + Guid.NewGuid().ToString("N")[..10]);
        _paths = GraphSampleWorkspace.WriteTo(_parent).Roots.Select(r => r.Path).ToArray();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_parent, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static async Task<string> CreateIndexedWorkspaceAsync(HttpClient client, string[] paths)
    {
        using var created = await client.PostAsJsonAsync("/api/workspaces", new { name = "shop", paths });
        created.EnsureSuccessStatusCode();
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        using var build = await client.PostAsJsonAsync("/api/index/build", new { workspaceId = id });
        build.EnsureSuccessStatusCode();
        for (int i = 0; i < 400; i++)
        {
            var statuses = await client.GetFromJsonAsync<JsonElement[]>("/api/index/status?workspaceId=" + id);
            if (statuses!.All(s => s.GetProperty("state").GetString() == "ready")) return id;
            await Task.Delay(50);
        }

        Assert.Fail("The workspace indexes did not become ready.");
        return id;
    }

    [Fact]
    public async Task Graph_OfATwoRootWorkspace_ReturnsLayersNodesAndCrossRootEdges()
    {
        using var client = _factory.CreateClient();
        var id = await CreateIndexedWorkspaceAsync(client, _paths);

        var graph = await client.GetFromJsonAsync<JsonElement>($"/api/index/graph?workspaceId={id}&query=payment&depth=2&maxNodes=50");

        Assert.Equal("payment", graph.GetProperty("query").GetString());
        Assert.True(graph.GetProperty("indexed").GetBoolean());
        Assert.True(graph.GetProperty("layersInferred").GetBoolean());
        Assert.Equal(2, graph.GetProperty("depth").GetInt32());
        Assert.Equal(50, graph.GetProperty("maxNodes").GetInt32());
        Assert.Equal(0, graph.GetProperty("unindexedRoots").GetArrayLength());
        var layers = graph.GetProperty("layers").EnumerateArray().ToList();
        Assert.Equal(["ui", "api", "application", "domain", "infrastructure", "tests"], layers.Select(l => l.GetProperty("id").GetString()));
        Assert.Equal("Application", layers[2].GetProperty("label").GetString());
        var node = layers[2].GetProperty("nodes")[0];
        Assert.Equal(
            ("api:src/services/paymentService.ts", "api", "src/services/paymentService.ts", "PaymentService", "class", 4, 0, true, "directory services"),
            (node.GetProperty("id").GetString(), node.GetProperty("root").GetString(), node.GetProperty("path").GetString(),
                node.GetProperty("symbol").GetString(), node.GetProperty("kind").GetString(), node.GetProperty("line").GetInt32(),
                node.GetProperty("depth").GetInt32(), node.GetProperty("seed").GetBoolean(), node.GetProperty("layerRule").GetString()));
        var crossRoot = graph.GetProperty("edges").EnumerateArray().First(e => e.GetProperty("kind").GetString() == "imports" && e.GetProperty("crossRoot").GetBoolean());
        Assert.StartsWith("mobil:", crossRoot.GetProperty("from").GetString());
        Assert.StartsWith("api:", crossRoot.GetProperty("to").GetString());
        Assert.Equal(JsonValueKind.Number, crossRoot.GetProperty("line").ValueKind);
        Assert.Equal(JsonValueKind.String, crossRoot.GetProperty("target").ValueKind);
        var truncated = graph.GetProperty("truncated");
        Assert.Equal((false, false), (truncated.GetProperty("nodes").GetBoolean(), truncated.GetProperty("seeds").GetBoolean()));

        // Expanding one node: the same endpoint, started from the node's id.
        var expanded = await client.GetFromJsonAsync<JsonElement>(
            $"/api/index/graph?workspaceId={id}&depth=1&direction=dependents&nodeId=" + Uri.EscapeDataString("api:src/models/paymentDto.ts"));
        var ids = expanded.GetProperty("layers").EnumerateArray().SelectMany(l => l.GetProperty("nodes").EnumerateArray()).Select(n => n.GetProperty("id").GetString()).ToList();
        Assert.Contains("mobil:src/screens/CheckoutScreen.tsx", ids);
        Assert.Contains("api:src/repositories/paymentRepository.ts", ids);
    }

    [Fact]
    public async Task Graph_OfAPlainFolder_AndOfAFolderWithoutIndex()
    {
        using var client = _factory.CreateClient();
        var path = Uri.EscapeDataString(_paths[0]);

        var none = await client.GetFromJsonAsync<JsonElement>($"/api/index/graph?workspacePath={path}&query=payment");
        Assert.False(none.GetProperty("indexed").GetBoolean());
        Assert.Equal(0, none.GetProperty("layers").GetArrayLength());
        Assert.Equal("api", none.GetProperty("unindexedRoots")[0].GetString());

        using var build = await client.PostAsJsonAsync("/api/index/build", new { workspacePath = _paths[0] });
        build.EnsureSuccessStatusCode();
        JsonElement graph = default;
        for (int i = 0; i < 400; i++)
        {
            graph = await client.GetFromJsonAsync<JsonElement>($"/api/index/graph?workspacePath={path}&query=PaymentService&depth=1");
            if (graph.GetProperty("layers").GetArrayLength() > 0) break;
            await Task.Delay(50);
        }

        Assert.True(graph.GetProperty("indexed").GetBoolean());
        Assert.Contains(graph.GetProperty("layers").EnumerateArray(), l => l.GetProperty("id").GetString() == "application");
        Assert.DoesNotContain(graph.GetProperty("edges").EnumerateArray(), e => e.GetProperty("crossRoot").GetBoolean());
    }

    [Fact]
    public async Task BadRequests_AreRejected_AndTheRouteNeedsTheSessionToken()
    {
        using var client = _factory.CreateClient();
        var path = Uri.EscapeDataString(_paths[0]);

        using var noQuery = await client.GetAsync($"/api/index/graph?workspacePath={path}");
        Assert.Equal(HttpStatusCode.BadRequest, noQuery.StatusCode);
        using var noTarget = await client.GetAsync("/api/index/graph?query=payment");
        Assert.Equal(HttpStatusCode.BadRequest, noTarget.StatusCode);
        using var unknown = await client.GetAsync("/api/index/graph?workspaceId=does-not-exist&query=payment");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        using var anonymous = _factory.CreateAnonymousClient();
        using var denied = await anonymous.GetAsync($"/api/index/graph?workspacePath={path}&query=payment");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        // Hostile query text is data: it reaches SQL as a parameter and matches nothing.
        var injected = await client.GetFromJsonAsync<JsonElement>(
            $"/api/index/graph?workspacePath={path}&query=" + Uri.EscapeDataString("x' OR '1'='1'; DROP TABLE files;--"));
        Assert.Equal(JsonValueKind.Array, injected.GetProperty("layers").ValueKind);
    }

    [Fact]
    public async Task ChatTurn_ScriptedModelAnswersThePaymentQuestionWithCodeGraph_TheCardDataReachesTheStreamOnly()
    {
        var llm = new AgentTestHost.ScriptedLlm();
        llm.EnqueueToolCalls(("code_graph", """{"query":"payment"}"""));
        llm.EnqueueText("Ödeme sistemi dört katmana dokunuyor: UI, API, Application, Infrastructure.");
        using var client = _factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILlmClient>(llm);
                services.AddSingleton<ILlmClientFactory>(new SingleClientFactory(llm));
            }))
            .CreateClient();
        var id = await CreateIndexedWorkspaceAsync(client, _paths);
        var sessionId = "sess-" + Guid.NewGuid().ToString("N")[..8];

        using var response = await client.PostAsJsonAsync("/api/chat/stream", new
        {
            sessionId,
            userPrompt = "ödeme sisteminin bağlı olduğu bütün katmanları göster",
            modeId = "ask",
            providerId = "local-lmstudio",
            modelId = "mock-model",
            workspaceId = id
        });
        response.EnsureSuccessStatusCode();
        var stream = await response.Content.ReadAsStringAsync();

        // The system prompt tells the model which tool answers this kind of question.
        var system = llm.Requests[0].Messages[0].Content;
        Assert.Contains("call `code_graph`", system);
        Assert.Contains(llm.Requests[0].Tools!, t => t.Name == "code_graph");

        // The stream carries the structured graph on the tool result, for the card.
        var result = stream.Split('\n')
            .Where(l => l.StartsWith("data:", StringComparison.Ordinal))
            .Select(l => JsonElement.Parse(l[5..]))
            .Single(e => e.GetProperty("type").GetString() == "tool_result");
        var tool = result.GetProperty("tool");
        Assert.Equal("code_graph", tool.GetProperty("toolName").GetString());
        var display = JsonElement.Parse(tool.GetProperty("displayJson").GetString()!);
        Assert.Contains(display.GetProperty("layers").EnumerateArray(), l => l.GetProperty("id").GetString() == "infrastructure");
        Assert.Contains(display.GetProperty("edges").EnumerateArray(), e => e.GetProperty("crossRoot").GetBoolean());

        // The model got the text summary and never the JSON.
        var toolMessage = llm.Requests[1].Messages.Single(m => m.Role == "tool").Content;
        Assert.StartsWith("Code graph for 'payment': ", toolMessage);
        Assert.Contains("[Infrastructure] 1 files", toolMessage);
        Assert.DoesNotContain("\"layers\"", string.Join("\n", llm.Requests[1].Messages.Select(m => m.Content)));
        Assert.Contains("\"type\":\"done\"", stream);

        // The graph is stored with the message, so the card is there again when the chat is reopened.
        var session = await client.GetFromJsonAsync<JsonElement>("/api/chat/sessions/" + sessionId);
        var stored = session.GetProperty("messages").EnumerateArray()
            .SelectMany(m => m.GetProperty("toolCalls").EnumerateArray())
            .Single(t => t.GetProperty("toolName").GetString() == "code_graph");
        Assert.Equal(tool.GetProperty("displayJson").GetString(), stored.GetProperty("displayJson").GetString());
    }

    private sealed class SingleClientFactory(ILlmClient client) : ILlmClientFactory
    {
        public ILlmClient CreateClient(LlmProviderKind kind) => client;
    }
}
