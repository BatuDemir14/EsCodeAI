using EsCode.Application.Services.Rules;
using EsCode.Domain.Enums;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>Issue #18, "Zorunlu testler": a job writes in its own worktree, never in the user's folder.</summary>
public sealed class BackgroundJobRunTests : IDisposable
{
    private readonly BackgroundJobTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task AJobWritesAFile_InItsWorktree_TheUserFolderIsByteIdentical_AndItsBranchHasTheCommit()
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var head = BackgroundJobTestHost.Git(_host.Repo, "rev-parse", "HEAD");
        var before = BackgroundJobTestHost.Snapshot(_host.Repo);

        var job = await _host.RunToEndAsync("WRITE notes.txt arka-plan", workspace);

        Assert.Equal(AgentTaskStatus.Completed, job.Status);
        Assert.Equal(before, BackgroundJobTestHost.Snapshot(_host.Repo));
        Assert.False(File.Exists(Path.Combine(_host.Repo, "notes.txt")));

        // The worktree is outside the project, under the app data directory, created from the user's HEAD.
        var realRepo = WorkspacePathGuard.ResolveRealPath(_host.Repo)!;
        var realWorktree = WorkspacePathGuard.ResolveRealPath(job.WorktreePath!)!;
        Assert.False(WorkspacePathGuard.IsInside(realRepo, realWorktree));
        Assert.True(WorkspacePathGuard.IsInside(WorkspacePathGuard.ResolveRealPath(_host.DataDir)!, realWorktree));
        Assert.Equal(head, job.BaseCommit);
        Assert.Matches("^escode/[a-z0-9-]+-[0-9a-f]{8}$", job.BranchName!);

        // The branch has one commit on top of the base, with the file.
        Assert.Equal(job.ResultCommit, BackgroundJobTestHost.Git(_host.Repo, "rev-parse", "refs/heads/" + job.BranchName));
        Assert.Equal(head, BackgroundJobTestHost.Git(_host.Repo, "rev-parse", job.ResultCommit + "^"));
        Assert.Equal("arka-plan", BackgroundJobTestHost.Git(_host.Repo, "show", $"{job.ResultCommit}:notes.txt"));
        Assert.Equal(["notes.txt"], job.ModifiedFiles);
        Assert.Equal("main", BackgroundJobTestHost.Git(_host.Repo, "symbolic-ref", "--short", "HEAD"));

        var changes = await _host.Jobs.GetChangesAsync(job.Id);
        var change = Assert.Single(changes!);
        Assert.Equal(("notes.txt", "A", 1, 0), (change.Path, change.Status, change.AddedLines, change.RemovedLines));
        var file = await _host.Jobs.GetFileAsync(job.Id, "notes.txt");
        Assert.Equal((null, "arka-plan\n"), (file!.Original, file.Modified));
        Assert.Null(await _host.Jobs.GetFileAsync(job.Id, "readme.md"));
    }

    [Fact]
    public async Task TwoParallelJobs_WritingTheSameFile_EndOnTwoBranches_WithTheirOwnContent()
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var before = BackgroundJobTestHost.Snapshot(_host.Repo);

        var first = await _host.StartAsync("WRITE shared.txt birinci", workspace);
        var second = await _host.StartAsync("WRITE shared.txt ikinci", workspace);
        await Task.WhenAll(_host.Jobs.WaitForJobAsync(first.Id), _host.Jobs.WaitForJobAsync(second.Id)).WaitAsync(TimeSpan.FromMinutes(2));

        Assert.NotEqual(first.BranchName, second.BranchName);
        Assert.NotEqual(first.WorktreePath, second.WorktreePath);
        Assert.Equal("birinci", BackgroundJobTestHost.Git(_host.Repo, "show", $"{first.BranchName}:shared.txt"));
        Assert.Equal("ikinci", BackgroundJobTestHost.Git(_host.Repo, "show", $"{second.BranchName}:shared.txt"));
        Assert.Equal("base", File.ReadAllText(Path.Combine(_host.Repo, "shared.txt")).Trim());
        Assert.Equal(before, BackgroundJobTestHost.Snapshot(_host.Repo));
    }
}
