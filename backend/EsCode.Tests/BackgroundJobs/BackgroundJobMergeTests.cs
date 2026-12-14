using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>Issue #18, "uygula": applying a job's result to the user's branch, only when that is safe.</summary>
public sealed class BackgroundJobMergeTests : IDisposable
{
    private readonly BackgroundJobTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static string Git(string folder, params string[] args) => BackgroundJobTestHost.Git(folder, args);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Apply_OnACleanTree_BringsTheChangesIn_AndRemovesWorktreeAndBranch(bool squash)
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var job = await _host.RunToEndAsync("WRITE notes.txt uygulandi", workspace);
        var headBefore = Git(_host.Repo, "rev-parse", "HEAD");

        var result = await _host.Jobs.MergeAsync(job.Id, squash, job.ResultCommit);

        Assert.True(result.Success, result.Message);
        Assert.Equal("uygulandi\n", File.ReadAllText(Path.Combine(_host.Repo, "notes.txt")));
        Assert.Equal(headBefore, Git(_host.Repo, "rev-parse", "HEAD^1"));
        if (!squash) Assert.Equal(job.ResultCommit, Git(_host.Repo, "rev-parse", "HEAD^2"));
        else Assert.Throws<InvalidOperationException>(() => Git(_host.Repo, "rev-parse", "--verify", "--quiet", "HEAD^2"));
        Assert.Equal("main", Git(_host.Repo, "symbolic-ref", "--short", "HEAD"));
        Assert.Equal(string.Empty, Git(_host.Repo, "status", "--porcelain"));
        Assert.Equal((JobReviewState.Merged, true), (job.ReviewState, job.CleanedUp));
        Assert.False(Directory.Exists(job.WorktreePath));
        Assert.Equal(string.Empty, Git(_host.Repo, "branch", "--list", job.BranchName!));
        Assert.Single(Git(_host.Repo, "worktree", "list").Split('\n'));
    }

    [Fact]
    public async Task Apply_IsRefusedOnADirtyTree_AndTheUsersChangesAreKept()
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var job = await _host.RunToEndAsync("WRITE notes.txt x", workspace);
        _host.Write("readme.md", "kullanıcı yazıyor\n");
        var before = BackgroundJobTestHost.Snapshot(_host.Repo);

        var result = await _host.Jobs.MergeAsync(job.Id, false, job.ResultCommit);

        Assert.Equal(BackgroundJobActionStatus.Refused, result.Status);
        Assert.Contains("commit edilmemiş değişiklikler", result.Message);
        Assert.Equal(before, BackgroundJobTestHost.Snapshot(_host.Repo));
        Assert.Equal(JobReviewState.Open, job.ReviewState);
        Assert.True(Directory.Exists(job.WorktreePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Apply_WithAConflict_IsAborted_ListsTheFiles_AndLeavesTheRepositoryAsItWas(bool squash)
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var job = await _host.RunToEndAsync("WRITE shared.txt is-surumu", workspace);
        _host.Write("shared.txt", "kullanici-surumu\n");
        Git(_host.Repo, "commit", "-q", "-am", "kullanıcı");
        _host.Write("untracked.txt", "dokunma\n");
        var before = BackgroundJobTestHost.Snapshot(_host.Repo, indexEntries: true);

        var result = await _host.Jobs.MergeAsync(job.Id, squash, job.ResultCommit);

        Assert.Equal(BackgroundJobActionStatus.MergeConflict, result.Status);
        Assert.Equal(["shared.txt"], result.ConflictingFiles);
        Assert.Equal(before, BackgroundJobTestHost.Snapshot(_host.Repo, indexEntries: true));
        Assert.False(File.Exists(Path.Combine(_host.Repo, ".git", "MERGE_HEAD")));
        Assert.True(Directory.Exists(job.WorktreePath));
        Assert.Equal(JobReviewState.Open, job.ReviewState);
    }

    [Fact]
    public async Task Apply_AfterTheBranchMoved_MergesNothing()
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var job = await _host.RunToEndAsync("WRITE notes.txt incelendi", workspace);
        // Something moves the job branch after the review (an agent's terminal, another tool).
        var moved = Git(job.WorktreePath!, "commit-tree", "-p", job.ResultCommit!, "-m", "gizli", job.ResultCommit + "^{tree}");
        Git(_host.Repo, "update-ref", "refs/heads/" + job.BranchName, moved);
        var before = BackgroundJobTestHost.Snapshot(_host.Repo);

        var viaService = await _host.Jobs.MergeAsync(job.Id, false, job.ResultCommit);
        var direct = await _host.Get<IWorktreeService>().MergeAsync(_host.Repo, job.BranchName!, job.ResultCommit!, false, "m");

        Assert.False(viaService.Success);
        Assert.False(direct.Success);
        Assert.Contains("değişmiş", direct.Message);
        Assert.Equal(before, BackgroundJobTestHost.Snapshot(_host.Repo));
    }

    [Fact]
    public async Task Apply_WithAnOlderReviewedResult_MergesNothing()
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var job = await _host.RunToEndAsync("WRITE notes.txt x", workspace);

        var result = await _host.Jobs.MergeAsync(job.Id, false, job.BaseCommit);

        Assert.Equal(BackgroundJobActionStatus.InvalidState, result.Status);
        Assert.False(File.Exists(Path.Combine(_host.Repo, "notes.txt")));
    }

    [Fact]
    public async Task KeepAsBranch_RemovesTheWorktree_AndKeepsTheBranch()
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var job = await _host.RunToEndAsync("WRITE notes.txt dal", workspace);

        var result = await _host.Jobs.KeepAsBranchAsync(job.Id);

        Assert.True(result.Success, result.Message);
        Assert.False(Directory.Exists(job.WorktreePath));
        Assert.Equal(job.ResultCommit, Git(_host.Repo, "rev-parse", "refs/heads/" + job.BranchName));
        Assert.Single(Git(_host.Repo, "worktree", "list").Split('\n'));
    }
}
