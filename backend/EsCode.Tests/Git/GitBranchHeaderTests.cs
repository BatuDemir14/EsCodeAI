using System.Text.Json;
using EsCode.Tests.Api;

namespace EsCode.Tests.Git;

/// <summary>Branch name and ahead/behind counters, read from real repositories through the status endpoint.</summary>
public sealed class GitBranchHeaderTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly HttpClient _client;
    private readonly GitTestRepos _repos = new();

    public GitBranchHeaderTests(EsCodeApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _repos.Dispose();
    }

    private async Task<JsonElement> StatusAsync(string folder)
    {
        var response = await _client.GetAsync($"/api/git/status?workspacePath={Uri.EscapeDataString(folder)}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        return JsonElement.Parse(body);
    }

    [Fact]
    public async Task AheadAndBehind_AreCountedAgainstTheUpstreamBranch()
    {
        // "clone" tracks "api"; one commit is added on each side, then the clone fetches.
        var clone = Path.Combine(_repos.BaseDir, "clone");
        GitTestRepos.Git(_repos.BaseDir, "clone", _repos.ApiPath, clone);
        GitTestRepos.Git(clone, "config", "user.email", "test@example.invalid");
        GitTestRepos.Git(clone, "config", "user.name", "EsCode Test");
        GitTestRepos.Git(clone, "config", "commit.gpgsign", "false");
        File.WriteAllText(Path.Combine(clone, "local.txt"), "local\n");
        GitTestRepos.Git(clone, "add", "-A");
        GitTestRepos.Git(clone, "commit", "-m", "local one");
        File.WriteAllText(Path.Combine(clone, "local2.txt"), "local\n");
        GitTestRepos.Git(clone, "add", "-A");
        GitTestRepos.Git(clone, "commit", "-m", "local two");
        _repos.Write(_repos.ApiPath, "upstream.txt", "upstream\n");
        GitTestRepos.Git(_repos.ApiPath, "add", "-A");
        GitTestRepos.Git(_repos.ApiPath, "commit", "-m", "upstream one");
        GitTestRepos.Git(clone, "fetch");

        var status = await StatusAsync(clone);

        Assert.Equal("main", status.GetProperty("currentBranch").GetString());
        Assert.Equal(2, status.GetProperty("ahead").GetInt32());
        Assert.Equal(1, status.GetProperty("behind").GetInt32());
    }

    [Fact]
    public async Task RepositoryWithoutCommits_ReportsItsUnbornBranch()
    {
        var fresh = Path.Combine(_repos.BaseDir, "fresh");
        Directory.CreateDirectory(fresh);
        GitTestRepos.Git(fresh, "init");
        GitTestRepos.Git(fresh, "symbolic-ref", "HEAD", "refs/heads/trunk");

        var status = await StatusAsync(fresh);

        Assert.True(status.GetProperty("isGitRepo").GetBoolean());
        Assert.Equal("trunk", status.GetProperty("currentBranch").GetString());
        Assert.Equal(0, status.GetProperty("ahead").GetInt32());
    }
}
