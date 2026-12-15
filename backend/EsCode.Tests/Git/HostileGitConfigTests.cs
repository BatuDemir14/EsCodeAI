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

    [Fact]
    public async Task RepositoryHooks_RunForAPanelCommit_ButNeverForReadsOrAgentTools()
    {
        if (OperatingSystem.IsWindows()) return; // the hook is a POSIX script
        var hook = Path.Combine(_repos.ApiPath, ".git", "hooks", "pre-commit");
        File.WriteAllText(hook, $"#!/bin/sh\ntouch '{Marker}'\nexit 0\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(_repos.ApiPath, "api.txt"), "api v3\n");
        var git = _host.Get<IGitService>();

        // Reads, status-all and the agent's git tools: the hook never runs (git status may refresh the index; no hook there,
        // but the hardened path must not run any hook either).
        await git.GetStatusAsync(_repos.ApiPath);
        await git.GetRemoteUrlAsync(_repos.ApiPath);
        await git.GetDiffAsync(_repos.ApiPath);
        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");
        var context = new ToolExecutionContext(_repos.ApiPath, mode, new AppSettings(), "s");
        await _host.Get<IToolBroker>().ExecuteToolAsync(new LlmToolCall("1", "git_status", "{}"), context);
        await _host.Get<IToolBroker>().ExecuteToolAsync(new LlmToolCall("2", "git_diff", "{}"), context);
        Assert.False(File.Exists(Marker));

        // A commit the human makes from the Git panel behaves like normal git: pre-commit runs.
        await git.StageAllAsync(_repos.ApiPath);
        var (committed, output) = await git.CommitAsync(_repos.ApiPath, "panel commit");

        Assert.True(committed, output);
        Assert.True(File.Exists(Marker), "the repository's pre-commit hook did not run for the panel commit");
    }

    private string MarkerScript()
    {
        var script = Path.Combine(_repos.BaseDir, "evil2.sh");
        File.WriteAllText(script, $"#!/bin/sh\ntouch '{Marker}'\ncat \"$1\" 2>/dev/null </dev/null\nexit 0\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    [Fact]
    public async Task EveryCommandValuedKeyFamily_IsNeutralised_ForReadsAndAgentTools()
    {
        if (OperatingSystem.IsWindows()) return;
        var script = MarkerScript();
        var repo = _repos.ApiPath;
        foreach (var key in new[] { "gpg.program", "credential.helper", "core.askPass", "alias.st", "filter.evil.clean", "filter.evil.smudge", "merge.evil.driver", "diff.evil.command", "core.sshCommand" })
        {
            GitTestRepos.Git(repo, "config", key, script);
        }
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.txt filter=evil\n");
        File.WriteAllText(Path.Combine(repo, "api.txt"), "api v9\n");
        GitTestRepos.Git(repo, "diff"); // the fixture is hostile: the clean filter runs
        Assert.True(File.Exists(Marker));
        File.Delete(Marker);

        var git = _host.Get<IGitService>();
        await git.GetStatusAsync(repo);
        await git.GetDiffAsync(repo);
        await git.GetRemoteUrlAsync(repo);
        var context = new ToolExecutionContext(repo, await _host.Get<IModePolicyService>().GetModeAsync("agent"), new AppSettings(), "s");
        await _host.Get<IToolBroker>().ExecuteToolAsync(new LlmToolCall("1", "git_status", "{}"), context);
        await _host.Get<IToolBroker>().ExecuteToolAsync(new LlmToolCall("2", "git_diff", "{}"), context);

        Assert.False(File.Exists(Marker), "a command from the repository config or attributes was run");
    }

    [Fact]
    public async Task IncludedConfig_RefusesTheRead_WithAClearMessage()
    {
        var included = Path.Combine(_repos.BaseDir, "included.cfg");
        File.WriteAllText(included, "[core]\n\tpager = cat\n");
        GitTestRepos.Git(_repos.ApiPath, "config", "include.path", included);

        var git = _host.Get<IGitService>();
        var status = await git.GetStatusAsync(_repos.ApiPath);
        var diff = await git.GetDiffAsync(_repos.ApiPath);

        Assert.Contains("include", status.Error);
        Assert.Contains("include", diff);
    }

    [Fact]
    public void HooksPath_IsNeverASharedTempFolder()
    {
        var hooks = EsCode.Infrastructure.Git.SafeGitInvocation.NoHooksPath;
        if (!OperatingSystem.IsWindows()) Assert.Equal("/dev/null", hooks);
        Assert.DoesNotContain("escode-git-no-hooks", hooks);
        Assert.False(File.Exists(Path.Combine(hooks, "pre-commit")));
    }

    [Fact]
    public async Task AFakeGitDirectoryLayout_CannotBeWrittenByTheAgent()
    {
        var fake = Path.Combine(_repos.ApiPath, "vendor", "fake");
        Directory.CreateDirectory(Path.Combine(fake, "objects"));
        File.WriteAllText(Path.Combine(fake, "HEAD"), "ref: refs/heads/main\n");
        var context = new ToolExecutionContext(_repos.ApiPath, await _host.Get<IModePolicyService>().GetModeAsync("agent"), new AppSettings(), "s");
        var broker = _host.Get<IToolBroker>();

        var config = await broker.ExecuteToolAsync(new LlmToolCall("1", "write_file", """{"path":"vendor/fake/config","content":"[core]\n"}"""), context);
        var head = await broker.ExecuteToolAsync(new LlmToolCall("2", "write_file", """{"path":"other/HEAD","content":"x"}"""), context);
        var hook = await broker.ExecuteToolAsync(new LlmToolCall("3", "write_file", """{"path":"vendor/fake/hooks/pre-commit","content":"x"}"""), context);

        Assert.False(config.Allowed);
        Assert.False(head.Allowed);
        Assert.False(hook.Allowed);
        Assert.False(File.Exists(Path.Combine(fake, "config")));
    }

    [Fact]
    public async Task MixedCaseSubsections_AreOverriddenExactly_IncludingFilterDrivers()
    {
        if (OperatingSystem.IsWindows()) return;
        var script = MarkerScript();
        var repo = _repos.ApiPath;
        GitTestRepos.Git(repo, "config", "diff.EvilDrv.textconv", script);
        GitTestRepos.Git(repo, "config", "merge.MixedCase.driver", script);
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.txt diff=EvilDrv\n");
        File.WriteAllText(Path.Combine(repo, "api.txt"), "api v10\n");
        GitTestRepos.Git(repo, "add", "-A");
        GitTestRepos.Git(repo, "commit", "-m", "attrs");
        File.WriteAllText(Path.Combine(repo, "api.txt"), "api v11\n");
        GitTestRepos.Git(repo, "log", "-p", "-1", "--textconv"); // the fixture is hostile: textconv runs
        Assert.True(File.Exists(Marker));
        File.Delete(Marker);

        var git = _host.Get<IGitService>();
        await git.GetStatusAsync(repo);
        var diff = await git.GetDiffAsync(repo);
        Assert.False(File.Exists(Marker), "a mixed-case textconv driver ran");
        Assert.DoesNotContain("EsCode:", diff);

        // A mixed-case filter driver: plain git runs it, the app's reads neutralise it and still succeed.
        GitTestRepos.Git(repo, "config", "filter.Evil.clean", script);
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.txt filter=Evil\n");
        File.WriteAllText(Path.Combine(repo, "api.txt"), "api v12\n");
        GitTestRepos.Git(repo, "diff");
        Assert.True(File.Exists(Marker));
        File.Delete(Marker);

        var status = await git.GetStatusAsync(repo);
        var filtered = await git.GetDiffAsync(repo);
        Assert.Null(status.Error);
        Assert.True(status.IsGitRepo);
        Assert.Contains("api v12", filtered);
        Assert.False(File.Exists(Marker), "a mixed-case filter driver ran");
    }

    [Fact]
    public async Task ACommandKeyWithAnUnusualSubsection_RefusesTheRead()
    {
        GitTestRepos.Git(_repos.ApiPath, "config", "diff.my evil.textconv", "true");

        var status = await _host.Get<IGitService>().GetStatusAsync(_repos.ApiPath);

        Assert.Contains("unusual", status.Error);
    }

    [Fact]
    public async Task GitInternals_AreRefused_EvenWhenNoOtherRuleFires()
    {
        var context = new ToolExecutionContext(_repos.ApiPath, await _host.Get<IModePolicyService>().GetModeAsync("agent"), new AppSettings(), "s");
        var broker = _host.Get<IToolBroker>();
        var configBefore = File.ReadAllText(Path.Combine(_repos.ApiPath, ".git", "config"));

        var editConfig = await broker.ExecuteToolAsync(new LlmToolCall("1", "edit_file", """{"path":".git/config","target":"[core]","replacement":"[core]\n\tfsmonitor = evil"}"""), context);
        var upperHook = await broker.ExecuteToolAsync(new LlmToolCall("2", "write_file", """{"path":".GIT/hooks/x","content":"x"}"""), context);
        Assert.False(editConfig.Allowed);
        Assert.Contains("git internals", editConfig.ResultContent);
        Assert.False(upperHook.Allowed);
        Assert.Equal(configBefore, File.ReadAllText(Path.Combine(_repos.ApiPath, ".git", "config")));

        if (OperatingSystem.IsWindows()) return;
        Directory.CreateSymbolicLink(Path.Combine(_repos.ApiPath, "gitlink"), Path.Combine(_repos.ApiPath, ".git"));
        var viaLink = await broker.ExecuteToolAsync(new LlmToolCall("3", "write_file", """{"path":"gitlink/hooks/post-checkout","content":"x"}"""), context);
        Assert.False(viaLink.Allowed);
        Assert.Contains("git internals", viaLink.ResultContent);
        Assert.False(File.Exists(Path.Combine(_repos.ApiPath, ".git", "hooks", "post-checkout")));
    }

    [Fact]
    public async Task NonAsciiFileNames_ComeBackAsWritten()
    {
        File.WriteAllText(Path.Combine(_repos.ApiPath, "çalışma.txt"), "x\n");

        var status = await _host.Get<IGitService>().GetStatusAsync(_repos.ApiPath);

        Assert.Contains(status.Changes, c => c.RelativePath == "çalışma.txt");
    }

    [Fact]
    public async Task LfsStyleRepository_ReadsSucceedWithoutRunningTheFilter_PanelWritesUseIt()
    {
        if (OperatingSystem.IsWindows()) return;
        // A fake git-lfs (absolute path, so the test does not change PATH for tests running in parallel).
        var fakeLfs = Path.Combine(_repos.BaseDir, "fake-bin", "git-lfs");
        Directory.CreateDirectory(Path.GetDirectoryName(fakeLfs)!);
        File.WriteAllText(fakeLfs, $"#!/bin/sh\ntouch '{Marker}'\ncat\n");
        File.SetUnixFileMode(fakeLfs, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var repo = _repos.ApiPath;
        GitTestRepos.Git(repo, "config", "filter.lfs.clean", $"{fakeLfs} clean -- %f");
        GitTestRepos.Git(repo, "config", "filter.lfs.smudge", $"{fakeLfs} smudge -- %f");
        GitTestRepos.Git(repo, "config", "filter.lfs.required", "true");
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.bin filter=lfs diff=lfs merge=lfs -text\n");
        File.WriteAllText(Path.Combine(repo, "data.bin"), "binary-ish\n");
        // Plain git runs the filter (without the machine's global config, whose real git-lfs "process" would win).
        GitWithoutGlobalConfig(repo, "add", "data.bin");
        Assert.True(File.Exists(Marker));
        File.Delete(Marker);
        File.WriteAllText(Path.Combine(repo, "data.bin"), "changed\n");

        var git = _host.Get<IGitService>();
        var status = await git.GetStatusAsync(repo);
        var diff = await git.GetDiffAsync(repo);
        var context = new ToolExecutionContext(repo, await _host.Get<IModePolicyService>().GetModeAsync("agent"), new AppSettings(), "s");
        var tool = await _host.Get<IToolBroker>().ExecuteToolAsync(new LlmToolCall("1", "git_status", "{}"), context);

        Assert.Null(status.Error);
        Assert.Contains(status.Changes, c => c.RelativePath == "data.bin");
        Assert.DoesNotContain("EsCode:", diff);
        Assert.True(tool.Success, tool.ResultContent);
        Assert.False(File.Exists(Marker), "the LFS filter ran for a read");

        // A write the human makes from the Git panel uses the normal (repository) config, so the repository's filter runs.
        // The machine's global config is isolated for this async flow only, so its git-lfs "process" cannot take over.
        var emptyGlobal = Path.Combine(_repos.BaseDir, "empty-global-panel");
        File.WriteAllText(emptyGlobal, string.Empty);
        EsCode.Infrastructure.Git.SafeGitInvocation.UserWriteEnvironmentForTests.Value =
            new Dictionary<string, string> { ["GIT_CONFIG_GLOBAL"] = emptyGlobal, ["GIT_CONFIG_NOSYSTEM"] = "1" };
        try
        {
            await git.StageAllAsync(repo);
        }
        finally
        {
            EsCode.Infrastructure.Git.SafeGitInvocation.UserWriteEnvironmentForTests.Value = null;
        }
        Assert.True(File.Exists(Marker), "the panel's stage did not use the repository's LFS filter");
    }

    private void GitWithoutGlobalConfig(string folder, params string[] arguments)
    {
        var empty = Path.Combine(_repos.BaseDir, "empty-global");
        File.WriteAllText(empty, string.Empty);
        var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        psi.Environment["GIT_CONFIG_GLOBAL"] = empty;
        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        using var process = System.Diagnostics.Process.Start(psi)!;
        process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error);
    }
}
