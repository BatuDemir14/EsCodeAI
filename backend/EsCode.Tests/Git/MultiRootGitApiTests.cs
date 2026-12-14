using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Tests.Api;

namespace EsCode.Tests.Git;

/// <summary>Per-root Git over HTTP: two real repositories and one plain folder in a single workspace.</summary>
public sealed class MultiRootGitApiTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly HttpClient _client;
    private readonly GitTestRepos _repos = new();

    public MultiRootGitApiTests(EsCodeApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _repos.Dispose();
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {body}");
        return JsonElement.Parse(body);
    }

    private async Task<(string Id, string Api, string Mobil, string Docs)> CreateWorkspaceAsync()
    {
        var created = await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces",
            new { name = "shop", paths = new[] { _repos.ApiPath, _repos.MobilPath, _repos.DocsPath } }));
        var roots = created.GetProperty("roots");
        return (created.GetProperty("id").GetString()!,
            roots[0].GetProperty("id").GetString()!,
            roots[1].GetProperty("id").GetString()!,
            roots[2].GetProperty("id").GetString()!);
    }

    private async Task<Dictionary<string, JsonElement>> StatusAllAsync(string workspaceId)
    {
        var all = await JsonAsync(await _client.GetAsync($"/api/git/status-all?workspaceId={workspaceId}"));
        return all.EnumerateArray().ToDictionary(r => r.GetProperty("rootName").GetString()!);
    }

    private static string[] Changes(JsonElement root, bool? staged = null) =>
        root.GetProperty("changes").EnumerateArray()
            .Where(c => staged is null || c.GetProperty("isStaged").GetBoolean() == staged)
            .Select(c => c.GetProperty("relativePath").GetString()!)
            .ToArray();

    [Fact]
    public async Task StatusAll_ReportsEachRootSeparately_AndAPlainFolderAsNotARepo()
    {
        var ws = await CreateWorkspaceAsync();

        var all = await JsonAsync(await _client.GetAsync($"/api/git/status-all?workspaceId={ws.Id}"));

        Assert.Equal(new[] { "api", "mobil", "docs" }, all.EnumerateArray().Select(r => r.GetProperty("rootName").GetString()).ToArray());
        Assert.Equal(new[] { ws.Api, ws.Mobil, ws.Docs }, all.EnumerateArray().Select(r => r.GetProperty("rootId").GetString()).ToArray());

        var api = all[0];
        Assert.True(api.GetProperty("isRepo").GetBoolean());
        Assert.Equal("main", api.GetProperty("branch").GetString());
        Assert.Equal(0, api.GetProperty("ahead").GetInt32());
        Assert.Equal(0, api.GetProperty("behind").GetInt32());
        Assert.Empty(Changes(api));

        var mobil = all[1];
        Assert.True(mobil.GetProperty("isRepo").GetBoolean());
        Assert.Equal("develop", mobil.GetProperty("branch").GetString());

        var docs = all[2];
        Assert.False(docs.GetProperty("isRepo").GetBoolean());
        Assert.Equal(string.Empty, docs.GetProperty("branch").GetString());
        Assert.Empty(Changes(docs));
    }

    [Fact]
    public async Task ChangeInOneRepo_DoesNotShowInTheOther()
    {
        var ws = await CreateWorkspaceAsync();
        _repos.Write(_repos.ApiPath, "api.txt", "api v2\n");
        _repos.Write(_repos.ApiPath, "src/new.cs", "class New {}\n");

        var all = await StatusAllAsync(ws.Id);

        Assert.Contains("api.txt", Changes(all["api"]));
        Assert.Contains(Changes(all["api"]), p => p.StartsWith("src/", StringComparison.Ordinal));
        Assert.Empty(Changes(all["mobil"]));
        Assert.False(all["docs"].GetProperty("isRepo").GetBoolean());
    }

    [Fact]
    public async Task StageAndCommit_AreScopedToTheirRoot()
    {
        var ws = await CreateWorkspaceAsync();
        _repos.Write(_repos.ApiPath, "api.txt", "api v2\n");
        _repos.Write(_repos.MobilPath, "mobil.txt", "mobil v2\n");
        var mobilHead = GitTestRepos.Git(_repos.MobilPath, "rev-parse", "HEAD");

        // Stage one file in each repository, addressed by workspace + root id.
        await JsonAsync(await _client.PostAsJsonAsync("/api/git/stage", new { workspaceId = ws.Id, rootId = ws.Api, path = "api.txt" }));
        await JsonAsync(await _client.PostAsJsonAsync("/api/git/stage", new { workspaceId = ws.Id, rootId = ws.Mobil, path = "mobil.txt" }));
        var staged = await StatusAllAsync(ws.Id);
        Assert.Equal(new[] { "api.txt" }, Changes(staged["api"], staged: true));
        Assert.Equal(new[] { "mobil.txt" }, Changes(staged["mobil"], staged: true));

        // Commit in "api" only.
        var commit = await JsonAsync(await _client.PostAsJsonAsync("/api/git/commit",
            new { workspaceId = ws.Id, rootId = ws.Api, message = "api: v2" }));
        Assert.True(commit.GetProperty("success").GetBoolean());

        var after = await StatusAllAsync(ws.Id);
        Assert.Empty(Changes(after["api"]));
        Assert.Equal("api: v2", GitTestRepos.Git(_repos.ApiPath, "log", "-1", "--pretty=%s"));
        // "mobil" is untouched: same staged file, same HEAD.
        Assert.Equal(new[] { "mobil.txt" }, Changes(after["mobil"], staged: true));
        Assert.Equal(mobilHead, GitTestRepos.Git(_repos.MobilPath, "rev-parse", "HEAD"));

        // Unstage in "mobil" by root id; the single-root status endpoint agrees.
        await JsonAsync(await _client.PostAsJsonAsync("/api/git/unstage", new { workspaceId = ws.Id, rootId = ws.Mobil, path = "mobil.txt" }));
        var mobil = await JsonAsync(await _client.GetAsync($"/api/git/status?workspaceId={ws.Id}&rootId={ws.Mobil}"));
        Assert.Equal("develop", mobil.GetProperty("currentBranch").GetString());
        Assert.Equal(new[] { "mobil.txt" }, Changes(mobil, staged: false));
    }

    [Fact]
    public async Task Diff_ByRootId_ReturnsOnlyThatRepositorysDiff()
    {
        var ws = await CreateWorkspaceAsync();
        _repos.Write(_repos.ApiPath, "api.txt", "api v2\n");

        var apiDiff = await JsonAsync(await _client.GetAsync($"/api/git/diff?workspaceId={ws.Id}&rootId={ws.Api}"));
        var mobilDiff = await JsonAsync(await _client.GetAsync($"/api/git/diff?workspaceId={ws.Id}&rootId={ws.Mobil}"));

        Assert.Contains("+api v2", apiDiff.GetProperty("diff").GetString());
        Assert.Equal(string.Empty, mobilDiff.GetProperty("diff").GetString());
    }

    [Fact]
    public async Task InitOnThePlainRoot_TurnsOnlyThatRootIntoARepo()
    {
        var ws = await CreateWorkspaceAsync();

        var init = await JsonAsync(await _client.PostAsJsonAsync("/api/git/init", new { workspaceId = ws.Id, rootId = ws.Docs }));
        Assert.True(init.GetProperty("success").GetBoolean());

        var all = await StatusAllAsync(ws.Id);
        Assert.True(all["docs"].GetProperty("isRepo").GetBoolean());
        Assert.Equal(new[] { "readme.md" }, Changes(all["docs"]));
        Assert.Empty(Changes(all["api"]));
    }

    [Fact]
    public async Task UnknownWorkspaceOrRoot_IsNotFound_AndAMultiRootWorkspaceNeedsARootId()
    {
        var ws = await CreateWorkspaceAsync();

        await JsonAsync(await _client.GetAsync("/api/git/status-all?workspaceId=nope"), HttpStatusCode.NotFound);
        await JsonAsync(await _client.GetAsync("/api/git/status-all"), HttpStatusCode.BadRequest);
        await JsonAsync(await _client.GetAsync($"/api/git/status?workspaceId={ws.Id}&rootId=nope"), HttpStatusCode.NotFound);
        await JsonAsync(await _client.PostAsJsonAsync("/api/git/stage-all", new { workspaceId = ws.Id, rootId = "nope" }), HttpStatusCode.NotFound);
        var ambiguous = await JsonAsync(await _client.GetAsync($"/api/git/status?workspaceId={ws.Id}"), HttpStatusCode.BadRequest);
        Assert.Contains("rootId", ambiguous.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WorkspacePath_StillAddressesASingleFolder()
    {
        _repos.Write(_repos.MobilPath, "mobil.txt", "mobil v2\n");

        var status = await JsonAsync(await _client.GetAsync($"/api/git/status?workspacePath={Uri.EscapeDataString(_repos.MobilPath)}"));
        await JsonAsync(await _client.PostAsJsonAsync("/api/git/stage", new { workspacePath = _repos.MobilPath, path = "mobil.txt" }));
        var staged = await JsonAsync(await _client.GetAsync($"/api/git/status?workspacePath={Uri.EscapeDataString(_repos.MobilPath)}"));

        Assert.Equal("develop", status.GetProperty("currentBranch").GetString());
        Assert.Equal(new[] { "mobil.txt" }, Changes(status, staged: false));
        Assert.Equal(new[] { "mobil.txt" }, Changes(staged, staged: true));
    }
}
