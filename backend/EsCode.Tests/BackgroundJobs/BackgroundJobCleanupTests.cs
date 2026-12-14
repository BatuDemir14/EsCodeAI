using EsCode.Application.Interfaces;
using EsCode.Domain.Enums;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>Issue #18, "at" and start-up clean-up; restart turns running jobs into interrupted ones.</summary>
public sealed class BackgroundJobCleanupTests : IDisposable
{
    private readonly BackgroundJobTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static string Git(string folder, params string[] args) => BackgroundJobTestHost.Git(folder, args);

    [Fact]
    public async Task Discard_RemovesWorktreeAndBranch_AndTheUsersRepoIsByteIdenticalThroughout()
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var before = BackgroundJobTestHost.Snapshot(_host.Repo);
        var job = await _host.RunToEndAsync("WRITE notes.txt atilacak", workspace);

        var result = await _host.Jobs.DiscardAsync(job.Id);

        Assert.True(result.Success, result.Message);
        Assert.Equal((JobReviewState.Discarded, true), (job.ReviewState, job.CleanedUp));
        Assert.False(Directory.Exists(job.WorktreePath));
        Assert.Equal(string.Empty, Git(_host.Repo, "branch", "--list", job.BranchName!));
        Assert.Single(Git(_host.Repo, "worktree", "list").Split('\n'));
        Assert.Equal(before, BackgroundJobTestHost.Snapshot(_host.Repo));
        Assert.Null(await _host.Get<IChatRepository>().GetSessionAsync(job.SessionId!));
        Assert.Null(await _host.Jobs.GetChangesAsync(job.Id));
    }

    [Fact]
    public async Task StartupCleanup_FinishesAnInterruptedDiscard_AndRemovesOrphans()
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var job = await _host.RunToEndAsync("WRITE notes.txt x", workspace);
        // The app stopped after the user discarded the job but before the clean-up ran; and a folder nobody owns.
        _host.Get<IMultiAgentManager>().UpdateJob(job.Id, j => j.ReviewState = JobReviewState.Discarded);
        var worktrees = _host.Get<IWorktreeService>();
        var orphan = await worktrees.CreateAsync(await worktrees.InspectAsync(_host.Repo), "66666666666666666666666666666666", "sahipsiz");
        Assert.Equal(3, Git(_host.Repo, "worktree", "list").Split('\n').Length);

        _host.Restart();
        await _host.Jobs.RecoverAsync();

        Assert.Single(Git(_host.Repo, "worktree", "list").Split('\n'));
        Assert.False(Directory.Exists(job.WorktreePath));
        Assert.False(Directory.Exists(orphan.WorktreePath));
        Assert.Equal(string.Empty, Git(_host.Repo, "branch", "--list", job.BranchName!));
        Assert.True(_host.Get<IMultiAgentManager>().GetJob(job.Id)!.CleanedUp);
    }

    [Fact]
    public async Task AfterARestart_ARunningJobIsInterrupted_ItsWorktreeIsKept_AndItsWorkCommittedForReview()
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var job = await _host.RunToEndAsync("hiçbir şey yazma", workspace);
        // As if the app stopped while the job was still writing.
        job.Status = AgentTaskStatus.Running;
        job.ResultCommit = null;
        _host.Get<IAgentJobRepository>().UpsertJob(job);
        _host.Write("yarim.txt", "yarım kalan iş\n", job.WorktreePath);

        _host.Restart();
        var reloaded = _host.Get<IMultiAgentManager>().GetJob(job.Id)!;
        Assert.Equal(AgentTaskStatus.Interrupted, reloaded.Status);
        await _host.Jobs.RecoverAsync();

        Assert.True(Directory.Exists(reloaded.WorktreePath));
        Assert.NotNull(reloaded.ResultCommit);
        Assert.Equal("yarım kalan iş", Git(_host.Repo, "show", $"{reloaded.ResultCommit}:yarim.txt"));
        Assert.Equal(["yarim.txt"], reloaded.ModifiedFiles);
        var merge = await _host.Jobs.MergeAsync(job.Id, false, reloaded.ResultCommit);
        Assert.True(merge.Success, merge.Message);
        Assert.True(File.Exists(Path.Combine(_host.Repo, "yarim.txt")));
    }

    [Fact]
    public async Task AFolderThatIsNotARepository_CannotHostAJob_AndTheReasonIsClear()
    {
        var plain = Path.Combine(_host.BaseDir, "duz-klasor");
        Directory.CreateDirectory(plain);
        var workspace = await _host.CreateWorkspaceAsync(plain);

        var check = await _host.Jobs.CheckRootAsync(workspace.Id, null);
        var start = await _host.Jobs.StartAsync(new("bir iş", "agent", null, null, workspace.Id, null));

        Assert.False(check.IsAvailable);
        Assert.False(start.Success);
        Assert.Contains("Git deposu değil", start.Message);
        Assert.Empty(_host.Get<IMultiAgentManager>().GetJobs());
    }

    [Fact]
    public async Task InAMultiRootWorkspace_TheRootIsChosenByRootId()
    {
        var plain = Path.Combine(_host.BaseDir, "docs");
        Directory.CreateDirectory(plain);
        var workspace = await _host.CreateWorkspaceAsync(plain, _host.Repo);

        var withoutRoot = await _host.Jobs.StartAsync(new("WRITE a.txt x", "agent", null, null, workspace.Id, null));
        var job = await _host.StartAsync("WRITE a.txt x", workspace, workspace.Roots[1].Id);
        await _host.Jobs.WaitForJobAsync(job.Id).WaitAsync(TimeSpan.FromMinutes(1));

        Assert.False(withoutRoot.Success);
        Assert.Contains("kökü seçin", withoutRoot.Message);
        Assert.Equal((workspace.Roots[1].Id, _host.Repo), (job.RootId, job.RootPath));
        Assert.Equal("x", Git(_host.Repo, "show", $"{job.BranchName}:a.txt"));
    }
}
