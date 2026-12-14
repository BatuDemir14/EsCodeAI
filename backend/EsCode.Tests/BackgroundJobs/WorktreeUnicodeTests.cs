using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>Turkish text in file names, contents and commit messages survives every Git call, on every OS.</summary>
public sealed class WorktreeUnicodeTests : IDisposable
{
    private const string FileName = "çalışma-ğüşıöç İ.txt";
    private const string Content = "Iğdır'da şöförün çöğüş ılık İstanbul\n";
    private const string Message = "İş: çağrı düzeltmesi (ğüşıöç)";

    private readonly BackgroundJobTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task CommitReviewAndMerge_KeepTurkishNamesContentsAndMessages()
    {
        var worktrees = _host.Get<IWorktreeService>();
        var created = await worktrees.CreateAsync(await worktrees.InspectAsync(_host.Repo), "77777777777777777777777777777777", "Türkçe iş");
        var worktree = new JobWorktree(_host.Repo, created.WorktreePath, created.GitDir, created.BaseCommit);
        _host.Write(FileName, Content, created.WorktreePath);

        var tip = await worktrees.CommitAllAsync(worktree, Message);

        Assert.Equal(Message, BackgroundJobTestHost.Git(_host.Repo, "log", "-1", "--format=%s", tip));
        var change = Assert.Single(await worktrees.GetChangesAsync(_host.Repo, created.BaseCommit, tip));
        Assert.Equal(FileName, change.Path);
        var file = await worktrees.GetFileVersionsAsync(_host.Repo, created.BaseCommit, tip, FileName);
        Assert.Equal((null, Content), (file.Original, file.Modified));

        var merge = await worktrees.MergeAsync(_host.Repo, created.BranchName, tip, squash: false, "Birleştir: " + Message);
        Assert.True(merge.Success, merge.Message);
        Assert.Equal("Birleştir: " + Message, BackgroundJobTestHost.Git(_host.Repo, "log", "-1", "--format=%s"));
        Assert.Equal(Content, File.ReadAllText(Path.Combine(_host.Repo, FileName)));
    }

    [Fact]
    public async Task AJobWritingATurkishFile_EndsWithItOnItsBranch()
    {
        var workspace = await _host.CreateWorkspaceAsync();

        var job = await _host.RunToEndAsync("WRITE ğüşıöç.txt Iğdır-şöför", workspace);

        Assert.Equal(["ğüşıöç.txt"], job.ModifiedFiles);
        Assert.Equal("Iğdır-şöför", BackgroundJobTestHost.Git(_host.Repo, "show", $"{job.ResultCommit}:ğüşıöç.txt"));
        Assert.Contains(job.Name, BackgroundJobTestHost.Git(_host.Repo, "log", "-1", "--format=%s", job.ResultCommit!));
    }
}
