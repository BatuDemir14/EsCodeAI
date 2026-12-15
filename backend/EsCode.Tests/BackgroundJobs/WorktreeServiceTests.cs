using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Rules;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>Creating and removing job worktrees in a temp repository, and what is refused.</summary>
public sealed class WorktreeServiceTests : IDisposable
{
    private readonly BackgroundJobTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private IWorktreeService Worktrees => _host.Get<IWorktreeService>();

    [Fact]
    public async Task Create_PutsTheWorktreeUnderTheDataDirectory_FromHead_OnANewBranch_WithoutTouchingTheUserRepo()
    {
        _host.Write("dirty.txt", "kullanıcının commit edilmemiş değişikliği\n");
        BackgroundJobTestHost.Git(_host.Repo, "add", "dirty.txt");
        _host.Write("readme.md", "düzenlendi\n");
        var before = BackgroundJobTestHost.Snapshot(_host.Repo);

        var inspection = await Worktrees.InspectAsync(_host.Repo);
        Assert.True(inspection.IsAvailable, inspection.Reason);
        Assert.Equal("main", inspection.CurrentBranch);
        var created = await Worktrees.CreateAsync(inspection, "0123456789abcdef0123456789abcdef", "Testleri düzelt!");

        Assert.Equal("escode/testleri-duzelt-01234567", created.BranchName);
        Assert.Equal(BackgroundJobTestHost.Git(_host.Repo, "rev-parse", "HEAD"), created.BaseCommit);
        Assert.Equal(created.BaseCommit, BackgroundJobTestHost.Git(created.WorktreePath, "rev-parse", "HEAD"));
        Assert.True(WorkspacePathGuard.IsInside(
            WorkspacePathGuard.ResolveRealPath(Worktrees.WorktreesDirectory)!, WorkspacePathGuard.ResolveRealPath(created.WorktreePath)!));
        // Uncommitted changes of the user are not carried over.
        Assert.False(File.Exists(Path.Combine(created.WorktreePath, "dirty.txt")));
        Assert.Equal("proje\n", File.ReadAllText(Path.Combine(created.WorktreePath, "readme.md")));
        Assert.Equal(before, BackgroundJobTestHost.Snapshot(_host.Repo));
    }

    [Fact]
    public async Task Inspect_RefusesAFolderThatIsNotARepository_WithAClearReason()
    {
        var plain = Path.Combine(_host.BaseDir, "plain");
        Directory.CreateDirectory(plain);

        var inspection = await Worktrees.InspectAsync(plain);

        Assert.False(inspection.IsAvailable);
        Assert.Contains("Git deposu değil", inspection.Reason);
    }

    [Fact]
    public async Task Inspect_RefusesABareRepository_AMergeInProgress_AndOneOfOurWorktrees()
    {
        var bare = Path.Combine(_host.BaseDir, "bare.git");
        BackgroundJobTestHost.Git(_host.BaseDir, "init", "--bare", bare);
        Assert.Contains("bare", (await Worktrees.InspectAsync(bare)).Reason);

        var created = await Worktrees.CreateAsync(await Worktrees.InspectAsync(_host.Repo), "feedfacefeedfacefeedfacefeedface", "iş");
        Assert.Contains("zaten EsCode", (await Worktrees.InspectAsync(created.WorktreePath)).Reason);

        BackgroundJobTestHost.Git(_host.Repo, "checkout", "-q", "-b", "other");
        _host.Write("shared.txt", "other\n");
        BackgroundJobTestHost.Git(_host.Repo, "commit", "-q", "-am", "other");
        BackgroundJobTestHost.Git(_host.Repo, "checkout", "-q", "main");
        _host.Write("shared.txt", "main\n");
        BackgroundJobTestHost.Git(_host.Repo, "commit", "-q", "-am", "main");
        Assert.ThrowsAny<InvalidOperationException>(() => BackgroundJobTestHost.Git(_host.Repo, "merge", "other"));

        var inspection = await Worktrees.InspectAsync(_host.Repo);
        Assert.False(inspection.IsAvailable);
        Assert.Contains("yarım kalmış", inspection.Reason);
    }

    [Fact]
    public async Task Inspect_RefusesARepositoryWithoutCommits()
    {
        var empty = Path.Combine(_host.BaseDir, "empty");
        Directory.CreateDirectory(empty);
        BackgroundJobTestHost.Git(empty, "init");

        Assert.Contains("henüz commit yok", (await Worktrees.InspectAsync(empty)).Reason);
    }

    [Fact]
    public async Task Remove_DeletesOnlyOurWorktreeAndBranch_AndRefusesAnythingElse()
    {
        BackgroundJobTestHost.Git(_host.Repo, "branch", "kullanici-dali");
        var userWorktree = Path.Combine(_host.BaseDir, "user-worktree");
        BackgroundJobTestHost.Git(_host.Repo, "worktree", "add", "-q", userWorktree, "kullanici-dali");
        var created = await Worktrees.CreateAsync(await Worktrees.InspectAsync(_host.Repo), "abcdefabcdefabcdefabcdefabcdefab", "iş");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Worktrees.RemoveWorktreeAsync(_host.Repo, userWorktree));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Worktrees.RemoveWorktreeAsync(_host.Repo, _host.Repo));
        Assert.NotNull(await Worktrees.DeleteBranchAsync(_host.Repo, "kullanici-dali"));
        Assert.NotNull(await Worktrees.DeleteBranchAsync(_host.Repo, "main"));

        Assert.Null(await Worktrees.RemoveWorktreeAsync(_host.Repo, created.WorktreePath));
        Assert.Null(await Worktrees.DeleteBranchAsync(_host.Repo, created.BranchName));

        Assert.False(Directory.Exists(created.WorktreePath));
        Assert.True(Directory.Exists(userWorktree));
        var branches = BackgroundJobTestHost.Git(_host.Repo, "branch", "--format=%(refname:short)").Split('\n');
        Assert.Equal(["kullanici-dali", "main"], branches.Order(StringComparer.Ordinal).ToArray());
        var list = BackgroundJobTestHost.Git(_host.Repo, "worktree", "list", "--porcelain");
        Assert.DoesNotContain(created.WorktreePath, list);
        Assert.Contains("user-worktree", list);
    }

    [Fact]
    public async Task RemoveOrphans_RemovesWorktreesNoJobOwns_AndKeepsOwnedOnes()
    {
        var inspection = await Worktrees.InspectAsync(_host.Repo);
        var owned = await Worktrees.CreateAsync(inspection, "11111111111111111111111111111111", "kalan");
        var orphan = await Worktrees.CreateAsync(inspection, "22222222222222222222222222222222", "sahipsiz");

        var removed = await Worktrees.RemoveOrphansAsync([owned.WorktreePath], [_host.Repo]);

        Assert.Equal(1, removed);
        Assert.True(Directory.Exists(owned.WorktreePath));
        Assert.False(Directory.Exists(orphan.WorktreePath));
        var list = BackgroundJobTestHost.Git(_host.Repo, "worktree", "list", "--porcelain");
        Assert.DoesNotContain("22222222222222222222222222222222", list);
        Assert.Contains("11111111111111111111111111111111", list);
    }

    [Fact]
    public async Task CommitAll_CommitsEverythingOnTheJobBranch_AndReturnsTheTip()
    {
        var created = await Worktrees.CreateAsync(await Worktrees.InspectAsync(_host.Repo), "33333333333333333333333333333333", "iş");
        var worktree = new JobWorktree(_host.Repo, created.WorktreePath, created.GitDir, created.BaseCommit);
        Assert.Equal(created.BaseCommit, await Worktrees.CommitAllAsync(worktree, "boş"));

        _host.Write("yeni/dosya.txt", "içerik\n", created.WorktreePath);
        File.Delete(Path.Combine(created.WorktreePath, "readme.md"));
        var tip = await Worktrees.CommitAllAsync(worktree, "iş bitti");

        Assert.Equal(tip, BackgroundJobTestHost.Git(_host.Repo, "rev-parse", "refs/heads/" + created.BranchName));
        var changes = await Worktrees.GetChangesAsync(_host.Repo, created.BaseCommit, tip);
        Assert.Equal(["readme.md:D", "yeni/dosya.txt:A"], changes.Select(c => $"{c.Path}:{c.Status}").Order(StringComparer.Ordinal).ToArray());
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Worktrees.CommitAllAsync(worktree with { WorktreePath = _host.Repo }, "kullanıcının deposu"));
    }
}
