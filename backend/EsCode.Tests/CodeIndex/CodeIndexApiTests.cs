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
/// The index over HTTP on the in-memory host: build in the background, status, delete, and a chat turn in
/// Ask mode that must not change anything in the project folder.
/// </summary>
public sealed class CodeIndexApiTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly EsCodeApiFactory _factory;
    private readonly string _workspace;

    public CodeIndexApiTests(EsCodeApiFactory factory)
    {
        _factory = factory;
        _workspace = Path.Combine(Path.GetTempPath(), "EsCodeIndexApi_" + Guid.NewGuid().ToString("N")[..10]);
        SampleProject.WriteTo(_workspace);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Build_RunsInTheBackground_StatusReportsCounts_DeleteRemovesTheIndex()
    {
        using var client = _factory.CreateClient();
        var query = "/api/index/status?workspacePath=" + Uri.EscapeDataString(_workspace);

        var none = await StatusAsync(client, query);
        Assert.False(none.GetProperty("exists").GetBoolean());
        Assert.Equal("none", none.GetProperty("state").GetString());

        using var accepted = await client.PostAsJsonAsync("/api/index/build", new { workspacePath = _workspace });
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

        var ready = await WaitForAsync(client, query, s => s.GetProperty("state").GetString() == "ready");
        Assert.True(ready.GetProperty("exists").GetBoolean());
        Assert.Equal(13, ready.GetProperty("fileCount").GetInt32());
        Assert.True(ready.GetProperty("symbolCount").GetInt32() >= 20);
        Assert.True(ready.GetProperty("edgeCount").GetInt32() > 0);
        Assert.Equal(JsonValueKind.String, ready.GetProperty("lastUpdatedUtc").ValueKind);
        Assert.Equal(13, ready.GetProperty("lastRun").GetProperty("processedFiles").GetInt32());
        Assert.Equal(JsonValueKind.Null, ready.GetProperty("error").ValueKind);

        // The index is below the host's temp data directory and nowhere in the project.
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(_factory.DataDirectory, "index"), "*.db"));
        Assert.False(Directory.Exists(Path.Combine(_workspace, ".ai")));

        using var deleted = await client.DeleteAsync("/api/index?workspacePath=" + Uri.EscapeDataString(_workspace));
        deleted.EnsureSuccessStatusCode();
        var gone = await StatusAsync(client, query);
        Assert.False(gone.GetProperty("exists").GetBoolean());
        Assert.Equal(0, gone.GetProperty("fileCount").GetInt32());
    }

    [Fact]
    public async Task WorkspaceId_TargetsEveryRoot_AndRootIdNarrowsIt()
    {
        using var client = _factory.CreateClient();
        var second = _workspace + "_b";
        SampleProject.Write(second, "lib/Other.cs", "public class OtherThing { }");
        try
        {
            using var created = await client.PostAsJsonAsync("/api/workspaces", new { name = "pair", paths = new[] { _workspace, second } });
            created.EnsureSuccessStatusCode();
            using var workspace = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var id = workspace.RootElement.GetProperty("id").GetString();
            var secondRootId = workspace.RootElement.GetProperty("roots")[1].GetProperty("id").GetString();

            using var build = await client.PostAsJsonAsync("/api/index/build", new { workspaceId = id, rootId = secondRootId });
            Assert.Equal(HttpStatusCode.Accepted, build.StatusCode);

            JsonElement[] statuses = [];
            for (int i = 0; i < 200; i++)
            {
                statuses = [.. (await client.GetFromJsonAsync<JsonElement>($"/api/index/status?workspaceId={id}")).EnumerateArray()];
                if (statuses[1].GetProperty("state").GetString() == "ready") break;
                await Task.Delay(50);
            }

            Assert.Equal(2, statuses.Length);
            Assert.Equal("none", statuses[0].GetProperty("state").GetString());
            Assert.Equal("ready", statuses[1].GetProperty("state").GetString());
            Assert.Equal(secondRootId, statuses[1].GetProperty("rootId").GetString());
            Assert.Equal(1, statuses[1].GetProperty("fileCount").GetInt32());
        }
        finally
        {
            try { Directory.Delete(second, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task HostStart_RefreshesExistingIndexes_PickingUpFilesChangedWhileItWasDown()
    {
        using var client = _factory.CreateClient();
        using var created = await client.PostAsJsonAsync("/api/workspaces", new { name = "restart", paths = new[] { _workspace } });
        created.EnsureSuccessStatusCode();
        var query = "/api/index/status?workspacePath=" + Uri.EscapeDataString(_workspace);
        using var build = await client.PostAsJsonAsync("/api/index/build", new { workspacePath = _workspace });
        build.EnsureSuccessStatusCode();
        var first = await WaitForAsync(client, query, s => s.GetProperty("state").GetString() == "ready");

        // Changed on disk behind the app's back, then a second host over the same data directory starts.
        SampleProject.Write(_workspace, "src/Shapes/Triangle.cs", "namespace Shapes;\npublic class Triangle : IShape { public double Area() => 2; }\n");
        using var restarted = _factory.WithWebHostBuilder(_ => { });
        using var secondClient = restarted.CreateClient();

        var refreshed = await WaitForAsync(
            secondClient,
            query,
            s => s.GetProperty("fileCount").GetInt32() == first.GetProperty("fileCount").GetInt32() + 1 &&
                 s.GetProperty("state").GetString() == "ready");

        Assert.Equal(1, refreshed.GetProperty("lastRun").GetProperty("processedFiles").GetInt32());
    }

    [Fact]
    public async Task DeleteRightAfterBuild_DoesNotLeaveAnIndexBehind()
    {
        using var client = _factory.CreateClient();
        var target = "workspacePath=" + Uri.EscapeDataString(_workspace);

        using var build = await client.PostAsJsonAsync("/api/index/build", new { workspacePath = _workspace, force = true });
        using var deleted = await client.DeleteAsync("/api/index?" + target);
        deleted.EnsureSuccessStatusCode();

        // Whether the build had started or was still queued, the delete wins. A queued build is only dropped once the
        // background worker reaches it, so wait (bounded) until nothing is queued or running instead of a fixed delay.
        var status = await WaitForAsync(
            client,
            "/api/index/status?" + target,
            s => s.GetProperty("state").GetString() is not ("queued" or "indexing"));
        Assert.False(status.GetProperty("exists").GetBoolean());
        Assert.Equal("none", status.GetProperty("state").GetString());
    }

    [Fact]
    public async Task BadTargets_AreRejected()
    {
        using var client = _factory.CreateClient();

        using var noTarget = await client.PostAsJsonAsync("/api/index/build", new { });
        Assert.Equal(HttpStatusCode.BadRequest, noTarget.StatusCode);

        using var unknownWorkspace = await client.GetAsync("/api/index/status?workspaceId=does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, unknownWorkspace.StatusCode);

        using var missingFolder = await client.PostAsJsonAsync("/api/index/build", new { workspacePath = Path.Combine(_workspace, "nope") });
        Assert.Equal(HttpStatusCode.NotFound, missingFolder.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/index/status?workspacePath=x")]
    [InlineData("POST", "/api/index/build")]
    [InlineData("DELETE", "/api/index?workspacePath=x")]
    public async Task IndexRoutes_RequireTheSessionToken(string method, string url)
    {
        using var anonymous = _factory.CreateAnonymousClient();

        using var response = await anonymous.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AskModeTurn_LeavesTheProjectFolderUntouched(bool withIndex)
    {
        var llm = new AgentTestHost.ScriptedLlm();
        llm.EnqueueToolCalls(
            ("read_file", """{"path":"src/Shapes/Circle.cs"}"""),
            ("search_code", """{"query":"IShape"}"""),
            ("code_references", """{"symbol":"IShape"}"""),
            ("list_directory", """{"path":"."}"""));
        llm.EnqueueText("IShape is implemented by Circle.");
        using var client = _factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILlmClient>(llm);
                services.AddSingleton<ILlmClientFactory>(new SingleClientFactory(llm));
            }))
            .CreateClient();

        if (withIndex)
        {
            using var build = await client.PostAsJsonAsync("/api/index/build", new { workspacePath = _workspace });
            build.EnsureSuccessStatusCode();
            await WaitForAsync(client, "/api/index/status?workspacePath=" + Uri.EscapeDataString(_workspace), s => s.GetProperty("state").GetString() == "ready");
        }

        var before = CodeIndexIntegrationTests.Snapshot(_workspace);

        using var response = await client.PostAsJsonAsync("/api/chat/stream", new
        {
            sessionId = "sess-" + Guid.NewGuid().ToString("N")[..8],
            userPrompt = "Where is IShape used?",
            modeId = "ask",
            providerId = "local-lmstudio",
            modelId = "mock-model",
            workspacePath = _workspace
        });
        response.EnsureSuccessStatusCode();
        var stream = await response.Content.ReadAsStringAsync();

        Assert.Contains("\"type\":\"done\"", stream);
        Assert.Equal(4, stream.Split("\"type\":\"tool_start\"").Length - 1);
        Assert.Equal(before, CodeIndexIntegrationTests.Snapshot(_workspace));
        Assert.False(Directory.Exists(Path.Combine(_workspace, ".ai")));

        // The model saw the code map only when an index existed, and the code tool answered either way.
        var system = llm.Requests[0].Messages[0].Content;
        Assert.Equal(withIndex, system.Contains("<code_index_map>", StringComparison.Ordinal));
        var toolResults = string.Join("\n", llm.Requests[1].Messages.Select(m => m.Content));
        Assert.Contains(withIndex ? "src/Shapes/Circle.cs:3  implements IShape" : "No code index exists", toolResults);
    }

    private static async Task<JsonElement> StatusAsync(HttpClient client, string url) =>
        (await client.GetFromJsonAsync<JsonElement>(url))[0];

    private static async Task<JsonElement> WaitForAsync(HttpClient client, string url, Func<JsonElement, bool> done)
    {
        JsonElement status = default;
        for (int i = 0; i < 400; i++)
        {
            status = await StatusAsync(client, url);
            if (done(status)) return status;
            await Task.Delay(50);
        }

        Assert.Fail($"The index did not reach the expected state; last status: {status.GetRawText()}");
        return status;
    }

    private sealed class SingleClientFactory(ILlmClient client) : ILlmClientFactory
    {
        public ILlmClient CreateClient(LlmProviderKind kind) => client;
    }
}
