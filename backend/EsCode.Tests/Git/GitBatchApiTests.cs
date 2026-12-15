using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Tests.Api;

namespace EsCode.Tests.Git;

/// <summary>The bulk Git endpoints over HTTP, each acting on the root it names only.</summary>
public sealed class GitBatchApiTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly HttpClient _client;
    private readonly GitTestRepos _repos = new();

    public GitBatchApiTests(EsCodeApiFactory factory)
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

    private async Task<(string Id, string Api, string Mobil)> CreateWorkspaceAsync()
    {
        var created = await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces",
            new { name = "shop", paths = new[] { _repos.ApiPath, _repos.MobilPath } }));
        var roots = created.GetProperty("roots");
        return (created.GetProperty("id").GetString()!, roots[0].GetProperty("id").GetString()!, roots[1].GetProperty("id").GetString()!);
    }

    [Fact]
    public async Task StagePaths_StagesInTheNamedRootOnly_AndUnstageAllUndoesIt()
    {
        var ws = await CreateWorkspaceAsync();
        _repos.Write(_repos.ApiPath, "a.txt", "a\n");
        _repos.Write(_repos.ApiPath, "b.txt", "b\n");
        _repos.Write(_repos.MobilPath, "a.txt", "a\n");

        await JsonAsync(await _client.PostAsJsonAsync("/api/git/stage-paths",
            new { workspaceId = ws.Id, rootId = ws.Api, paths = new[] { "a.txt", "b.txt" } }));

        Assert.Equal("A  a.txt\nA  b.txt", GitTestRepos.Git(_repos.ApiPath, "status", "--porcelain"));
        Assert.Equal("?? a.txt", GitTestRepos.Git(_repos.MobilPath, "status", "--porcelain"));

        await JsonAsync(await _client.PostAsJsonAsync("/api/git/unstage-all", new { workspaceId = ws.Id, rootId = ws.Api }));
        Assert.Equal("?? a.txt\n?? b.txt", GitTestRepos.Git(_repos.ApiPath, "status", "--porcelain"));
    }

    [Fact]
    public async Task StashPaths_ThenListApplyAndDrop_ByReference()
    {
        var ws = await CreateWorkspaceAsync();
        _repos.Write(_repos.MobilPath, "mobil.txt", "mobil v2\n");

        await JsonAsync(await _client.PostAsJsonAsync("/api/git/stash-paths",
            new { workspaceId = ws.Id, rootId = ws.Mobil, paths = new[] { "mobil.txt" }, message = "deneme" }));
        var list = await JsonAsync(await _client.GetAsync($"/api/git/stashes?workspaceId={ws.Id}&rootId={ws.Mobil}"));
        var entry = Assert.Single(list.EnumerateArray());
        Assert.Equal("stash@{0}", entry.GetProperty("ref").GetString());
        Assert.Equal("deneme", entry.GetProperty("message").GetString());
        Assert.Equal("develop", entry.GetProperty("branch").GetString());

        await JsonAsync(await _client.PostAsJsonAsync("/api/git/stashes/apply", new { workspaceId = ws.Id, rootId = ws.Mobil, stashRef = "stash@{0}" }));
        Assert.Equal("mobil v2\n", File.ReadAllText(Path.Combine(_repos.MobilPath, "mobil.txt")));
        await JsonAsync(await _client.PostAsJsonAsync("/api/git/stashes/drop", new { workspaceId = ws.Id, rootId = ws.Mobil, stashRef = "stash@{0}" }));
        var empty = await JsonAsync(await _client.GetAsync($"/api/git/stashes?workspaceId={ws.Id}&rootId={ws.Mobil}"));
        Assert.Equal(0, empty.GetArrayLength());
    }

    [Fact]
    public async Task BadPathsAndStashRefs_Are400_AndGitFailuresCarryGitsMessage()
    {
        var ws = await CreateWorkspaceAsync();

        var escape = await JsonAsync(await _client.PostAsJsonAsync("/api/git/discard-paths",
            new { workspaceId = ws.Id, rootId = ws.Api, paths = new[] { "../mobil/mobil.txt" }, deleteUntracked = true }), HttpStatusCode.BadRequest);
        Assert.Contains("escapes", escape.GetProperty("error").GetString());
        Assert.True(File.Exists(Path.Combine(_repos.MobilPath, "mobil.txt")));

        await JsonAsync(await _client.PostAsJsonAsync("/api/git/stashes/pop",
            new { workspaceId = ws.Id, rootId = ws.Api, stashRef = "--index" }), HttpStatusCode.BadRequest);

        var missing = await JsonAsync(await _client.PostAsJsonAsync("/api/git/stashes/drop",
            new { workspaceId = ws.Id, rootId = ws.Api, stashRef = "stash@{3}" }), HttpStatusCode.BadRequest);
        Assert.False(string.IsNullOrWhiteSpace(missing.GetProperty("error").GetString()));
    }
}
