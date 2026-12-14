using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Git;

/// <summary>The agent's git_status / git_diff tools, through the real broker, over two repositories and a plain folder.</summary>
public sealed class MultiRootGitToolTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private readonly GitTestRepos _repos = new();

    public MultiRootGitToolTests()
    {
        _repos.Write(_repos.ApiPath, "api.txt", "api v2\n");
        _repos.Write(_repos.MobilPath, "screens/Home.tsx", "export const Home = 1;\n");
    }

    public void Dispose()
    {
        _host.Dispose();
        _repos.Dispose();
    }

    private async Task<ToolExecutionRecord> CallAsync(string tool, string argsJson, Workspace? workspace = null)
    {
        var settings = await _host.Get<ISettingsService>().GetSettingsAsync();
        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");
        var context = new ToolExecutionContext(workspace ?? _repos.Workspace, mode, settings, "git-tool-session");
        return await _host.Get<IToolBroker>().ExecuteToolAsync(new LlmToolCall("c1", tool, argsJson), context);
    }

    [Fact]
    public async Task GitStatus_WithoutRoot_SummarisesEveryRoot()
    {
        var result = await CallAsync("git_status", "{}");

        Assert.True(result.Success, result.ResultContent);
        var text = result.ResultContent.Replace("\r\n", "\n");
        Assert.Contains("Git status of 3 workspace roots", text);
        Assert.Contains("Root: api\nBranch: main\nChanged Files:\n  M api.txt", text);
        Assert.Contains("Root: mobil\nBranch: develop\nChanged Files:\n  ?? screens/", text);
        Assert.Contains("Root: docs (not a Git repository)", text);
        Assert.True(text.IndexOf("Root: api", StringComparison.Ordinal) < text.IndexOf("Root: mobil", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GitStatus_WithRoot_ReportsOnlyThatRoot()
    {
        var mobil = await CallAsync("git_status", """{"root":"mobil"}""");
        var docs = await CallAsync("git_status", """{"root":"docs"}""");

        Assert.True(mobil.Success, mobil.ResultContent);
        Assert.Contains("Root: mobil", mobil.ResultContent);
        Assert.Contains("Branch: develop", mobil.ResultContent);
        Assert.Contains("screens/", mobil.ResultContent);
        Assert.DoesNotContain("api", mobil.ResultContent);
        Assert.DoesNotContain("docs", mobil.ResultContent);

        Assert.True(docs.Success, docs.ResultContent);
        Assert.Contains("Root: docs (not a Git repository)", docs.ResultContent);
    }

    [Fact]
    public async Task GitStatus_UnknownRoot_FailsAndListsTheOpenRoots()
    {
        var result = await CallAsync("git_status", """{"root":"web"}""");

        Assert.False(result.Success);
        Assert.Contains("unknown workspace root 'web'", result.ResultContent);
        Assert.Contains("api, mobil, docs", result.ResultContent);
    }

    [Fact]
    public async Task GitStatus_SingleRootWorkspace_KeepsTheOriginalOutput()
    {
        var result = await CallAsync("git_status", "{}", Workspace.SingleRoot(_repos.ApiPath));

        Assert.True(result.Success, result.ResultContent);
        Assert.StartsWith("Branch: main", result.ResultContent);
        Assert.Contains("M api.txt", result.ResultContent);
        Assert.DoesNotContain("Root:", result.ResultContent);
    }

    [Fact]
    public async Task GitDiff_WithoutArguments_ShowsEveryRootUnderItsName()
    {
        var result = await CallAsync("git_diff", "{}");

        Assert.True(result.Success, result.ResultContent);
        var text = result.ResultContent.Replace("\r\n", "\n");
        var api = text.IndexOf("### Root: api", StringComparison.Ordinal);
        var mobil = text.IndexOf("### Root: mobil", StringComparison.Ordinal);
        var docs = text.IndexOf("### Root: docs", StringComparison.Ordinal);
        Assert.True(api >= 0 && mobil > api && docs > mobil, text);
        Assert.Contains("+api v2", text[api..mobil]);
        Assert.Contains("(no unstaged diff)", text[mobil..docs]);
        Assert.Contains("(not a Git repository)", text[docs..]);
    }

    [Fact]
    public async Task GitDiff_ByRootOrAddress_IsLimitedToThatRoot()
    {
        var byRoot = await CallAsync("git_diff", """{"root":"api"}""");
        var byRootAndPath = await CallAsync("git_diff", """{"root":"api","path":"api.txt"}""");
        var byAddress = await CallAsync("git_diff", """{"path":"api:api.txt"}""");
        var otherRoot = await CallAsync("git_diff", """{"root":"mobil"}""");
        var crossRoot = await CallAsync("git_diff", """{"root":"mobil","path":"api:api.txt"}""");
        var escaping = await CallAsync("git_diff", """{"root":"mobil","path":"../api/api.txt"}""");

        Assert.Contains("+api v2", byRoot.ResultContent);
        Assert.Contains("+api v2", byRootAndPath.ResultContent);
        Assert.Contains("+api v2", byAddress.ResultContent);
        Assert.Equal("(no unstaged diff)", otherRoot.ResultContent);
        Assert.False(crossRoot.Success);
        Assert.DoesNotContain("+api v2", crossRoot.ResultContent);
        Assert.False(escaping.Success);
        Assert.DoesNotContain("+api v2", escaping.ResultContent);
    }
}
