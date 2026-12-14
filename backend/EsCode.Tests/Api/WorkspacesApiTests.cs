using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Tests.Workspaces;

namespace EsCode.Tests.Api;

/// <summary>The workspace endpoints over HTTP, against two temp folders.</summary>
public sealed class WorkspacesApiTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly EsCodeApiFactory _factory;
    private readonly HttpClient _client;
    private readonly TwoRootWorkspace _folders = new();

    public WorkspacesApiTests(EsCodeApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _folders.Write(_folders.ApiPath, "src/a.cs", "class OrderController {}");
        _folders.Write(_folders.MobilPath, "App.tsx", "const client = 'OrderController';");
    }

    public void Dispose()
    {
        _client.Dispose();
        _folders.Dispose();
    }

    private static string Q(string value) => Uri.EscapeDataString(value);

    private async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {body}");
        return JsonElement.Parse(body);
    }

    private async Task<(string Id, string ApiRootId, string MobilRootId)> CreateTwoRootWorkspaceAsync()
    {
        var created = await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces",
            new { name = "shop", paths = new[] { _folders.ApiPath, _folders.MobilPath } }));
        var roots = created.GetProperty("roots");
        return (created.GetProperty("id").GetString()!, roots[0].GetProperty("id").GetString()!, roots[1].GetProperty("id").GetString()!);
    }

    [Fact]
    public async Task CreateListGetDelete_Workspace()
    {
        var created = await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces",
            new { paths = new[] { _folders.ApiPath, _folders.MobilPath } }));
        var id = created.GetProperty("id").GetString()!;
        Assert.Equal("api", created.GetProperty("name").GetString());
        Assert.Equal(new[] { "api", "mobil" }, created.GetProperty("roots").EnumerateArray().Select(r => r.GetProperty("name").GetString()).ToArray());
        Assert.Equal(_folders.MobilPath, created.GetProperty("roots")[1].GetProperty("path").GetString());

        var list = await JsonAsync(await _client.GetAsync("/api/workspaces"));
        Assert.Contains(list.EnumerateArray(), w => w.GetProperty("id").GetString() == id);

        var single = await JsonAsync(await _client.GetAsync($"/api/workspaces/{id}"));
        Assert.Equal(2, single.GetProperty("roots").GetArrayLength());

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/workspaces/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/workspaces/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"/api/workspaces/{id}")).StatusCode);
        Assert.True(Directory.Exists(_folders.ApiPath));
    }

    [Fact]
    public async Task AddAndRemoveRoot_NamesAreUnique_AndBadFoldersAreRejected()
    {
        var otherApi = Path.Combine(_folders.BaseDir, "legacy", "api");
        Directory.CreateDirectory(otherApi);
        var created = await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces", new { paths = new[] { _folders.ApiPath } }));
        var id = created.GetProperty("id").GetString()!;

        var added = await JsonAsync(await _client.PostAsJsonAsync($"/api/workspaces/{id}/roots", new { path = otherApi }));
        Assert.Equal(new[] { "api", "api-2" }, added.GetProperty("roots").EnumerateArray().Select(r => r.GetProperty("name").GetString()).ToArray());
        var secondRootId = added.GetProperty("roots")[1].GetProperty("id").GetString()!;

        var missing = await JsonAsync(
            await _client.PostAsJsonAsync($"/api/workspaces/{id}/roots", new { path = Path.Combine(_folders.BaseDir, "missing") }),
            HttpStatusCode.BadRequest);
        Assert.Contains("does not exist", missing.GetProperty("error").GetString());
        await JsonAsync(await _client.PostAsJsonAsync($"/api/workspaces/{id}/roots", new { path = "relative/dir" }), HttpStatusCode.BadRequest);
        await JsonAsync(await _client.PostAsJsonAsync($"/api/workspaces/{id}/roots", new { path = otherApi }), HttpStatusCode.BadRequest);
        await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces/nope/roots", new { path = otherApi }), HttpStatusCode.NotFound);

        var removed = await JsonAsync(await _client.DeleteAsync($"/api/workspaces/{id}/roots/{secondRootId}"));
        Assert.Equal("api", Assert.Single(removed.GetProperty("roots").EnumerateArray()).GetProperty("name").GetString());
        await JsonAsync(await _client.DeleteAsync($"/api/workspaces/{id}/roots/{secondRootId}"), HttpStatusCode.NotFound);
        Assert.True(Directory.Exists(otherApi));
    }

    [Fact]
    public async Task Tree_ByWorkspaceId_ReturnsOneNodePerRoot_AndByRootIdOnlyThatRoot()
    {
        var (id, apiRootId, mobilRootId) = await CreateTwoRootWorkspaceAsync();

        var tree = await JsonAsync(await _client.GetAsync($"/api/workspace/tree?workspaceId={id}"));
        Assert.Equal("shop", tree.GetProperty("name").GetString());
        var roots = tree.GetProperty("children").EnumerateArray().ToList();
        Assert.Equal(new[] { "api", "mobil" }, roots.Select(r => r.GetProperty("name").GetString()).ToArray());
        Assert.Equal(apiRootId, roots[0].GetProperty("rootId").GetString());
        Assert.Equal(_folders.MobilPath, roots[1].GetProperty("rootPath").GetString());
        Assert.Equal("src", roots[0].GetProperty("children")[0].GetProperty("name").GetString());
        Assert.Equal("src/a.cs", roots[0].GetProperty("children")[0].GetProperty("children")[0].GetProperty("relativePath").GetString());
        Assert.Equal("App.tsx", roots[1].GetProperty("children")[0].GetProperty("relativePath").GetString());

        var mobil = await JsonAsync(await _client.GetAsync($"/api/workspace/tree?workspaceId={id}&rootId={mobilRootId}"));
        Assert.Equal("mobil", mobil.GetProperty("name").GetString());
        Assert.Equal(mobilRootId, mobil.GetProperty("rootId").GetString());
        Assert.Equal("App.tsx", Assert.Single(mobil.GetProperty("children").EnumerateArray()).GetProperty("name").GetString());

        await JsonAsync(await _client.GetAsync("/api/workspace/tree?workspaceId=nope"), HttpStatusCode.NotFound);
        await JsonAsync(await _client.GetAsync($"/api/workspace/tree?workspaceId={id}&rootId=nope"), HttpStatusCode.NotFound);

        // Opening a workspace makes it the active one, so it comes back after a restart.
        var settings = await JsonAsync(await _client.GetAsync("/api/settings"));
        Assert.Equal(id, settings.GetProperty("activeWorkspaceId").GetString());
        Assert.Equal(_folders.ApiPath, settings.GetProperty("activeWorkspacePath").GetString());
    }

    [Fact]
    public async Task File_ReadAndWrite_ByRootId_AndByAddress()
    {
        var (id, apiRootId, mobilRootId) = await CreateTwoRootWorkspaceAsync();

        var byRoot = await JsonAsync(await _client.GetAsync($"/api/workspace/file?workspaceId={id}&rootId={apiRootId}&path={Q("src/a.cs")}"));
        Assert.Equal("class OrderController {}", byRoot.GetProperty("content").GetString());
        Assert.Equal(("src/a.cs", "api"), (byRoot.GetProperty("path").GetString(), byRoot.GetProperty("rootName").GetString()));

        var byAddress = await JsonAsync(await _client.GetAsync($"/api/workspace/file?workspaceId={id}&path={Q("mobil:App.tsx")}"));
        Assert.Contains("OrderController", byAddress.GetProperty("content").GetString());
        Assert.Equal(mobilRootId, byAddress.GetProperty("rootId").GetString());

        var written = await JsonAsync(await _client.PutAsJsonAsync("/api/workspace/file",
            new { workspaceId = id, rootId = mobilRootId, path = "screens/Home.tsx", content = "home" }));
        Assert.True(written.GetProperty("saved").GetBoolean());
        Assert.Equal("home", File.ReadAllText(Path.Combine(_folders.MobilPath, "screens", "Home.tsx")));

        await JsonAsync(await _client.PutAsJsonAsync("/api/workspace/file",
            new { workspaceId = id, path = "api:src/b.cs", content = "class B {}" }));
        Assert.Equal("class B {}", File.ReadAllText(Path.Combine(_folders.ApiPath, "src", "b.cs")));
    }

    [Theory]
    [InlineData("api:../../etc/passwd", null)]
    [InlineData("api:../mobil/App.tsx", null)]
    [InlineData("../mobil/App.tsx", "api")]
    [InlineData("/etc/passwd", "api")]
    [InlineData("/etc/passwd", null)]
    public async Task File_PathOutsideItsRoot_IsRejected(string path, string? rootName)
    {
        var (id, apiRootId, _) = await CreateTwoRootWorkspaceAsync();
        var rootQuery = rootName is null ? string.Empty : $"&rootId={apiRootId}";

        var read = await JsonAsync(
            await _client.GetAsync($"/api/workspace/file?workspaceId={id}{rootQuery}&path={Q(path)}"),
            HttpStatusCode.BadRequest);
        Assert.Contains("Security Violation", read.GetProperty("error").GetString());

        var before = File.ReadAllText(Path.Combine(_folders.MobilPath, "App.tsx"));
        var write = await JsonAsync(
            await _client.PutAsJsonAsync("/api/workspace/file",
                new { workspaceId = id, rootId = rootName is null ? null : apiRootId, path, content = "overwritten" }),
            HttpStatusCode.BadRequest);
        Assert.Contains("Security Violation", write.GetProperty("error").GetString());
        Assert.Equal(before, File.ReadAllText(Path.Combine(_folders.MobilPath, "App.tsx")));
    }

    [Fact]
    public async Task File_UnknownWorkspaceRootOrAmbiguousPath_IsRejected()
    {
        var (id, _, _) = await CreateTwoRootWorkspaceAsync();

        await JsonAsync(await _client.GetAsync($"/api/workspace/file?workspaceId=nope&path={Q("api:src/a.cs")}"), HttpStatusCode.BadRequest);
        await JsonAsync(await _client.GetAsync($"/api/workspace/file?workspaceId={id}&rootId=nope&path={Q("src/a.cs")}"), HttpStatusCode.BadRequest);
        var ambiguous = await JsonAsync(await _client.GetAsync($"/api/workspace/file?workspaceId={id}&path={Q("src/a.cs")}"), HttpStatusCode.BadRequest);
        Assert.Contains("Ambiguous path", ambiguous.GetProperty("error").GetString());
        var unknown = await JsonAsync(await _client.GetAsync($"/api/workspace/file?workspaceId={id}&path={Q("web:index.html")}"), HttpStatusCode.BadRequest);
        Assert.Contains("Unknown workspace root", unknown.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Search_ByWorkspaceId_TagsHitsWithTheirRoot_AndRootIdNarrowsIt()
    {
        var (id, apiRootId, mobilRootId) = await CreateTwoRootWorkspaceAsync();

        var all = await JsonAsync(await _client.GetAsync($"/api/workspace/search?workspaceId={id}&query=OrderController"));
        var hits = all.EnumerateArray().Select(h => $"{h.GetProperty("rootName").GetString()}:{h.GetProperty("relativePath").GetString()}").ToArray();
        Assert.Contains("api:src/a.cs", hits);
        Assert.Contains("mobil:App.tsx", hits);
        Assert.Contains(all.EnumerateArray(), h => h.GetProperty("rootId").GetString() == apiRootId);

        var mobilOnly = await JsonAsync(await _client.GetAsync($"/api/workspace/search?workspaceId={id}&rootId={mobilRootId}&query=OrderController"));
        Assert.All(mobilOnly.EnumerateArray(), h => Assert.Equal("mobil", h.GetProperty("rootName").GetString()));
        Assert.NotEqual(0, mobilOnly.GetArrayLength());

        await JsonAsync(await _client.GetAsync("/api/workspace/search?workspaceId=nope&query=x"), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task PathBasedRequests_KeepWorking_WithTheirOldShapes()
    {
        var ws = Q(_folders.ApiPath);

        var tree = await JsonAsync(await _client.GetAsync($"/api/workspace/tree?workspacePath={ws}"));
        Assert.Equal("api", tree.GetProperty("name").GetString());
        Assert.Equal(string.Empty, tree.GetProperty("relativePath").GetString());
        Assert.Equal("src", tree.GetProperty("children")[0].GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, tree.GetProperty("rootId").ValueKind);

        var file = await JsonAsync(await _client.GetAsync($"/api/workspace/file?workspacePath={ws}&path={Q("src/a.cs")}"));
        Assert.Equal(new[] { "content", "path" }, file.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("src/a.cs", file.GetProperty("path").GetString());

        var saved = await JsonAsync(await _client.PutAsJsonAsync("/api/workspace/file",
            new { workspacePath = _folders.ApiPath, path = "src/c.cs", content = "class C {}" }));
        Assert.Equal(new[] { "path", "saved" }, saved.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("class C {}", File.ReadAllText(Path.Combine(_folders.ApiPath, "src", "c.cs")));

        var search = await JsonAsync(await _client.GetAsync($"/api/workspace/search?workspacePath={ws}&query=OrderController"));
        var hit = Assert.Single(search.EnumerateArray());
        Assert.Equal("src/a.cs", hit.GetProperty("relativePath").GetString());
        Assert.Equal(JsonValueKind.Null, hit.GetProperty("rootName").ValueKind);

        await JsonAsync(await _client.GetAsync($"/api/workspace/file?workspacePath={ws}&path={Q("../mobil/App.tsx")}"), HttpStatusCode.BadRequest);

        // Opening a folder the old way maps it to a single-root workspace and makes it active.
        var settings = await JsonAsync(await _client.GetAsync("/api/settings"));
        Assert.Equal(_folders.ApiPath, settings.GetProperty("activeWorkspacePath").GetString());
        var active = await JsonAsync(await _client.GetAsync($"/api/workspaces/{settings.GetProperty("activeWorkspaceId").GetString()}"));
        Assert.Equal(_folders.ApiPath, Assert.Single(active.GetProperty("roots").EnumerateArray()).GetProperty("path").GetString());
    }

    [Fact]
    public async Task OpeningARootOfTheActiveWorkspaceByPath_DoesNotReplaceTheActiveWorkspace()
    {
        var (id, _, _) = await CreateTwoRootWorkspaceAsync();
        await JsonAsync(await _client.GetAsync($"/api/workspace/tree?workspaceId={id}"));

        await JsonAsync(await _client.GetAsync($"/api/workspace/tree?workspacePath={Q(_folders.MobilPath)}"));

        var settings = await JsonAsync(await _client.GetAsync("/api/settings"));
        Assert.Equal(id, settings.GetProperty("activeWorkspaceId").GetString());
        Assert.Equal(_folders.ApiPath, settings.GetProperty("activeWorkspacePath").GetString());
    }

    [Fact]
    public async Task DeletingTheActiveWorkspace_ClearsTheActiveId()
    {
        var (id, _, _) = await CreateTwoRootWorkspaceAsync();
        await JsonAsync(await _client.GetAsync($"/api/workspace/tree?workspaceId={id}"));

        await _client.DeleteAsync($"/api/workspaces/{id}");

        var settings = await JsonAsync(await _client.GetAsync("/api/settings"));
        Assert.Equal(JsonValueKind.Null, settings.GetProperty("activeWorkspaceId").ValueKind);
    }

    [Fact]
    public async Task ChatSessions_CanBeListedByWorkspaceId()
    {
        var (id, _, _) = await CreateTwoRootWorkspaceAsync();
        var sessionId = "ws-session-" + Guid.NewGuid().ToString("N")[..6];
        await JsonAsync(await _client.PostAsJsonAsync("/api/chat/sessions",
            new { id = sessionId, title = "Shop work", workspacePath = _folders.ApiPath, workspaceId = id }));
        await JsonAsync(await _client.PostAsJsonAsync("/api/chat/sessions",
            new { id = sessionId + "-other", title = "Elsewhere", workspacePath = _folders.BaseDir, workspaceId = "another-workspace" }));

        var sessions = await JsonAsync(await _client.GetAsync($"/api/chat/sessions?workspaceId={id}"));
        var ids = sessions.EnumerateArray().Select(s => s.GetProperty("id").GetString()).ToArray();
        Assert.Contains(sessionId, ids);
        Assert.DoesNotContain(sessionId + "-other", ids);
        Assert.Equal(id, sessions.EnumerateArray().First(s => s.GetProperty("id").GetString() == sessionId).GetProperty("workspaceId").GetString());

        var byPath = await JsonAsync(await _client.GetAsync($"/api/chat/sessions?workspacePath={Q(_folders.ApiPath)}"));
        Assert.Contains(byPath.EnumerateArray(), s => s.GetProperty("id").GetString() == sessionId);
    }

    [Fact]
    public async Task OpenFolder_ReturnsTheSingleRootWorkspace_AndMakesItActive()
    {
        var multi = await CreateTwoRootWorkspaceAsync();
        await JsonAsync(await _client.GetAsync($"/api/workspace/tree?workspaceId={multi.Id}"));

        var opened = await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces/open", new { path = _folders.ApiPath }));
        var again = await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces/open", new { path = _folders.ApiPath }));

        // The folder is also a root of the two-root workspace, but opening it alone gives its own workspace.
        var id = opened.GetProperty("id").GetString()!;
        Assert.NotEqual(multi.Id, id);
        Assert.Equal(id, again.GetProperty("id").GetString());
        Assert.Equal("api", Assert.Single(opened.GetProperty("roots").EnumerateArray()).GetProperty("name").GetString());
        var settings = await JsonAsync(await _client.GetAsync("/api/settings"));
        Assert.Equal(id, settings.GetProperty("activeWorkspaceId").GetString());

        await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces/open", new { path = Path.Combine(_folders.BaseDir, "missing") }), HttpStatusCode.BadRequest);
        await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces/open", new { path = "relative/dir" }), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ActiveWorkspace_SurvivesASettingsSave_ThatCarriesItsId()
    {
        var (id, _, _) = await CreateTwoRootWorkspaceAsync();
        await JsonAsync(await _client.GetAsync($"/api/workspace/tree?workspaceId={id}"));

        // What the desktop app does on any settings change: read, edit, write the whole object back.
        var settings = await _client.GetFromJsonAsync<Dictionary<string, JsonElement>>("/api/settings");
        Assert.Equal(id, settings!["activeWorkspaceId"].GetString());
        settings["theme"] = JsonSerializer.SerializeToElement("light");
        await JsonAsync(await _client.PutAsJsonAsync("/api/settings", settings));

        var reloaded = await JsonAsync(await _client.GetAsync("/api/settings"));
        Assert.Equal(id, reloaded.GetProperty("activeWorkspaceId").GetString());
        var restored = await JsonAsync(await _client.GetAsync($"/api/workspaces/{id}"));
        Assert.Equal(new[] { _folders.ApiPath, _folders.MobilPath },
            restored.GetProperty("roots").EnumerateArray().Select(r => r.GetProperty("path").GetString()).ToArray());
    }

    [Fact]
    public async Task ProjectRules_ByWorkspaceId_CoverEveryRoot()
    {
        _folders.Write(_folders.ApiPath, "AGENTS.md", "api rules");
        _folders.Write(_folders.MobilPath, "CLAUDE.md", "mobil rules");
        var (id, _, _) = await CreateTwoRootWorkspaceAsync();

        var rules = await JsonAsync(await _client.GetAsync($"/api/customize/project-rules?workspaceId={id}"));
        var onlyApi = await JsonAsync(await _client.GetAsync($"/api/customize/project-rules?workspacePath={Q(_folders.ApiPath)}"));

        Assert.Equal(new[] { "api/AGENTS.md", "mobil/CLAUDE.md" }, rules.GetProperty("files").EnumerateArray()
            .Select(f => $"{f.GetProperty("rootLabel").GetString()}/{f.GetProperty("relativePath").GetString()}").ToArray());
        Assert.Equal("AGENTS.md", Assert.Single(onlyApi.GetProperty("files").EnumerateArray()).GetProperty("relativePath").GetString());
        await JsonAsync(await _client.GetAsync("/api/customize/project-rules?workspaceId=nope"), HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("GET", "/api/workspaces")]
    [InlineData("POST", "/api/workspaces/open")]
    [InlineData("GET", "/api/git/status-all?workspaceId=any")]
    [InlineData("POST", "/api/workspaces")]
    [InlineData("DELETE", "/api/workspaces/any")]
    [InlineData("POST", "/api/workspaces/any/roots")]
    [InlineData("DELETE", "/api/workspaces/any/roots/any")]
    public async Task WorkspaceEndpoints_Require_TheSessionToken(string method, string path)
    {
        using var anonymous = _factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "POST" ? JsonContent.Create(new { paths = new[] { _folders.ApiPath }, path = _folders.ApiPath }) : null
        };

        var response = await anonymous.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
