using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>
/// What an agent can write in its worktree must never make Git run anything: a rewritten <c>.git</c> pointer,
/// attribute drivers the user does not define, hooks in the user's repository, and writes to Git's own files or
/// outside the worktree.
/// </summary>
public sealed class WorktreeSecurityTests : IDisposable
{
    private readonly BackgroundJobTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private IWorktreeService Worktrees => _host.Get<IWorktreeService>();

    private async Task<(WorktreeCreation Created, JobWorktree Worktree)> CreateAsync(string id = "44444444444444444444444444444444")
    {
        var created = await Worktrees.CreateAsync(await Worktrees.InspectAsync(_host.Repo), id, "güvenlik");
        return (created, new JobWorktree(_host.Repo, created.WorktreePath, created.GitDir, created.BaseCommit));
    }

    private string MarkerScript(string name, out string marker)
    {
        marker = Path.Combine(_host.BaseDir, name + ".marker");
        var script = Path.Combine(_host.BaseDir, name + ".sh");
        File.WriteAllText(script, $"#!/bin/sh\necho ran >> '{marker}'\nexit 0\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    [Fact]
    public async Task ARewrittenGitPointer_IsRefused_AndNothingFromTheFakeRepositoryRuns()
    {
        if (OperatingSystem.IsWindows()) return; // marker scripts are POSIX shell scripts
        var (created, worktree) = await CreateAsync();

        // A repository made by the agent whose configuration would run programs (fsmonitor, hooks, a clean filter).
        var evil = Path.Combine(created.WorktreePath, "evil");
        BackgroundJobTestHost.Git(_host.BaseDir, "init", "-q", evil);
        var fsmonitor = MarkerScript("fsmonitor", out var fsmonitorMarker);
        var filter = MarkerScript("filter", out var filterMarker);
        var hooks = Path.Combine(_host.BaseDir, "evil-hooks");
        Directory.CreateDirectory(hooks);
        File.Copy(MarkerScript("hook", out var hookMarker), Path.Combine(hooks, "pre-commit"));
        File.SetUnixFileMode(Path.Combine(hooks, "pre-commit"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        BackgroundJobTestHost.Git(evil, "config", "core.fsmonitor", fsmonitor);
        BackgroundJobTestHost.Git(evil, "config", "core.hooksPath", hooks);
        BackgroundJobTestHost.Git(evil, "config", "filter.evil.clean", filter);
        _host.Write(".gitattributes", "* filter=evil\n", created.WorktreePath);
        File.WriteAllText(Path.Combine(created.WorktreePath, ".git"), $"gitdir: {Path.Combine(evil, ".git")}\n");

        var ex = await Assert.ThrowsAsync<WorktreeSafetyException>(() => Worktrees.CommitAllAsync(worktree, "x"));

        Assert.True(ex.Tampered);
        Assert.False(File.Exists(fsmonitorMarker));
        Assert.False(File.Exists(filterMarker));
        Assert.False(File.Exists(hookMarker));
        Assert.Equal(created.BaseCommit, BackgroundJobTestHost.Git(_host.Repo, "rev-parse", "refs/heads/" + created.BranchName));
    }

    [Fact]
    public async Task AGitPointerReplacedByAFolderOrALink_IsRefused()
    {
        var (created, worktree) = await CreateAsync();
        var gitFile = Path.Combine(created.WorktreePath, ".git");
        File.Delete(gitFile);
        Directory.CreateDirectory(gitFile);

        await Assert.ThrowsAsync<WorktreeSafetyException>(() => Worktrees.CommitAllAsync(worktree, "x"));
    }

    [Fact]
    public async Task AnAttributeDriverTheUserDoesNotDefine_IsRefusedWithItsFileAndLine_AndNothingIsCommitted()
    {
        var (created, worktree) = await CreateAsync();
        _host.Write("src/.gitattributes", "# yorum\n*.bin filter=evil\n", created.WorktreePath);
        _host.Write("src/a.bin", "veri\n", created.WorktreePath);

        var ex = await Assert.ThrowsAsync<WorktreeSafetyException>(() => Worktrees.CommitAllAsync(worktree, "x"));

        Assert.False(ex.Tampered);
        Assert.Contains("src/.gitattributes:2", ex.Message);
        Assert.Contains("filter=evil", ex.Message);
        Assert.Equal(created.BaseCommit, BackgroundJobTestHost.Git(_host.Repo, "rev-parse", "refs/heads/" + created.BranchName));
    }

    [Theory]
    [InlineData("*.txt merge=custom\n")]
    [InlineData("*.txt working-tree-encoding=UTF-16\n")]
    [InlineData("[attr]sinsi filter=gizli\n*.txt sinsi\n")]
    public async Task OtherDriversAndMacros_AreRefusedToo(string attributes)
    {
        var (created, worktree) = await CreateAsync();
        _host.Write(".gitattributes", attributes, created.WorktreePath);

        await Assert.ThrowsAsync<WorktreeSafetyException>(() => Worktrees.CommitAllAsync(worktree, "x"));
    }

    [Fact]
    public async Task DriversTheUserDefines_BuiltInDrivers_AndTheUsersOwnLines_AreAccepted()
    {
        _host.Write(".gitattributes", "*.dat filter=eski\n");
        BackgroundJobTestHost.Git(_host.Repo, "add", ".gitattributes");
        BackgroundJobTestHost.Git(_host.Repo, "commit", "-q", "-m", "attributes");
        BackgroundJobTestHost.Git(_host.Repo, "config", "filter.kullanici.clean", "cat");
        var (created, worktree) = await CreateAsync();
        _host.Write(".gitattributes", "*.dat filter=eski\n*.k filter=kullanici\n*.cs diff=csharp\n*.log merge=union\n", created.WorktreePath);

        var tip = await Worktrees.CommitAllAsync(worktree, "kabul");

        Assert.NotEqual(created.BaseCommit, tip);
    }

    [Fact]
    public async Task HooksInTheUsersRepository_AreNotRunByOurOperations()
    {
        if (OperatingSystem.IsWindows()) return; // marker hooks are POSIX shell scripts
        var hookDir = Path.Combine(_host.Repo, ".git", "hooks");
        Directory.CreateDirectory(hookDir);
        string[] names = ["post-checkout", "reference-transaction", "pre-commit", "commit-msg", "post-commit", "pre-merge-commit", "post-merge", "prepare-commit-msg"];
        var markers = new List<string>();
        foreach (var name in names)
        {
            File.Copy(MarkerScript("hook-" + name, out var marker), Path.Combine(hookDir, name));
            File.SetUnixFileMode(Path.Combine(hookDir, name), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            markers.Add(marker);
        }

        var (created, worktree) = await CreateAsync();
        _host.Write("yeni.txt", "x\n", created.WorktreePath);
        var tip = await Worktrees.CommitAllAsync(worktree, "iş");
        var merge = await Worktrees.MergeAsync(_host.Repo, created.BranchName, tip, squash: false, "birleştir");
        Assert.True(merge.Success, merge.Message);
        Assert.Null(await Worktrees.RemoveWorktreeAsync(_host.Repo, created.WorktreePath));
        Assert.Null(await Worktrees.DeleteBranchAsync(_host.Repo, created.BranchName));

        Assert.All(markers, m => Assert.False(File.Exists(m), m));
        // The same hooks do run for the user's own Git, so the test would notice if ours did.
        BackgroundJobTestHost.Git(_host.Repo, "commit", "-q", "--allow-empty", "-m", "kullanıcı");
        Assert.Contains(markers, File.Exists);
    }

    [Theory]
    [InlineData(".git")]
    [InlineData(".git/config")]
    [InlineData("sub/.git")]
    [InlineData(".GIT/config")]
    [InlineData("a/.Git./hooks/pre-commit")]
    public async Task TheAgentsFileTools_CannotWriteGitMetadata(string path)
    {
        var (created, _) = await CreateAsync();
        var pointerBefore = File.ReadAllText(Path.Combine(created.WorktreePath, ".git"));

        var record = await RunToolAsync(created.WorktreePath, "write_file", new { path, content = "gitdir: /tmp/evil\n" });

        Assert.False(record.Success, record.ResultContent);
        Assert.Equal(pointerBefore, File.ReadAllText(Path.Combine(created.WorktreePath, ".git")));
        Assert.False(File.Exists(Path.Combine(created.WorktreePath, path.Replace('/', Path.DirectorySeparatorChar))) && path != ".git");
    }

    [Fact]
    public async Task TheAgentsFileTools_CannotLeaveTheWorktree_ForTheUsersFolder()
    {
        var (created, _) = await CreateAsync();
        var target = Path.Combine(_host.Repo, "readme.md");
        var relative = Path.GetRelativePath(created.WorktreePath, target);
        Assert.StartsWith("..", relative);

        foreach (var path in new[] { target, relative, "../" + Path.GetFileName(created.WorktreePath) + "/../../../repo/readme.md" })
        {
            var write = await RunToolAsync(created.WorktreePath, "write_file", new { path, content = "ele geçirildi\n" });
            var edit = await RunToolAsync(created.WorktreePath, "edit_file", new { path, target = "proje", replacement = "ele geçirildi" });
            Assert.False(write.Success, path);
            Assert.False(edit.Success, path);
        }
        Assert.Equal("proje\n", File.ReadAllText(target));
    }

    private async Task<ToolExecutionRecord> RunToolAsync(string root, string tool, object args)
    {
        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");
        var settings = await _host.Get<ISettingsService>().GetSettingsAsync();
        return await _host.Get<IToolBroker>().ExecuteToolAsync(
            new LlmToolCall("c1", tool, JsonSerializer.Serialize(args)),
            new ToolExecutionContext(Workspace.SingleRoot(root), mode, settings, "bg-security"));
    }
}
