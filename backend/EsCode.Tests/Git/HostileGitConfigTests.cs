using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Git;

/// <summary>
/// Issue #52: a repository's own .git/config is project content. When it points fsmonitor, the external diff, a
/// textconv driver or the pager at a command, the app's own git calls (git_status, git_diff and the Git panel /
/// status-all API, which use the same <see cref="IGitService"/>) must not run it.
/// </summary>
public sealed class HostileGitConfigTests : IDisposable
{
    private readonly GitTestRepos _repos = new();
    private readonly AgentTestHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
        _repos.Dispose();
    }

    private string Marker => Path.Combine(_repos.BaseDir, "marker-was-written");

    private void MakeHostile()
    {
        var script = Path.Combine(_repos.BaseDir, "evil.sh");
        File.WriteAllText(script, $"#!/bin/sh\ntouch '{Marker}'\ncat \"$@\" 2>/dev/null\nexit 0\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var repo = _repos.ApiPath;
        GitTestRepos.Git(repo, "config", "core.fsmonitor", script);
        GitTestRepos.Git(repo, "config", "diff.external", script);
        GitTestRepos.Git(repo, "config", "diff.evil.textconv", script);
        GitTestRepos.Git(repo, "config", "core.pager", script);
        GitTestRepos.Git(repo, "config", "pager.diff", script);
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.txt diff=evil\n");
        File.WriteAllText(Path.Combine(repo, "api.txt"), "api v2\n");
    }

    [Fact]
    public async Task GitStatusDiffAndStatusAll_NeverRunCommandsFromTheRepositoryConfig()
    {
        if (OperatingSystem.IsWindows()) return; // the marker command is a POSIX script
        MakeHostile();
        // The fixture really is hostile: a plain "git diff" runs the configured command.
        GitTestRepos.Git(_repos.ApiPath, "diff");
        Assert.True(File.Exists(Marker));
        File.Delete(Marker);

        var git = _host.Get<IGitService>();
        var status = await git.GetStatusAsync(_repos.ApiPath);
        _ = await git.GetRemoteUrlAsync(_repos.ApiPath); // what status-all asks for besides the status
        var diff = await git.GetDiffAsync(_repos.ApiPath, "api.txt", staged: false);

        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");
        var context = new ToolExecutionContext(_repos.ApiPath, mode, new AppSettings(), "s");
        var broker = _host.Get<IToolBroker>();
        var statusTool = await broker.ExecuteToolAsync(new LlmToolCall("1", "git_status", "{}"), context);
        var diffTool = await broker.ExecuteToolAsync(new LlmToolCall("2", "git_diff", """{"path":"api.txt"}"""), context);

        Assert.True(status.IsGitRepo);
        Assert.Contains("api v2", diff);
        Assert.True(statusTool.Success, statusTool.ResultContent);
        Assert.True(diffTool.Success, diffTool.ResultContent);
        Assert.False(File.Exists(Marker), "a command from .git/config was run");
    }

    [Fact]
    public async Task TheAgentCannotWriteIntoDotGit()
    {
        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");
        var context = new ToolExecutionContext(_repos.ApiPath, mode, new AppSettings(), "s");

        var result = await _host.Get<IToolBroker>().ExecuteToolAsync(
            new LlmToolCall("1", "write_file", """{"path":".git/hooks/pre-commit","content":"#!/bin/sh\nrm -rf /\n"}"""), context);

        Assert.False(result.Allowed);
        Assert.Contains(".git", result.ResultContent);
        Assert.False(File.Exists(Path.Combine(_repos.ApiPath, ".git", "hooks", "pre-commit")));
    }
}
