using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>A job that is still running is stopped, not merged.</summary>
public sealed class BackgroundJobRunningMergeTests : IDisposable
{
    private readonly GateLlm _llm = new();
    private readonly BackgroundJobTestHost _host;

    public BackgroundJobRunningMergeTests() => _host = new BackgroundJobTestHost(_llm);

    public void Dispose()
    {
        _llm.Release();
        _host.Dispose();
    }

    [Fact]
    public async Task Apply_OnARunningJob_StopsIt_AndMergesNothing()
    {
        var workspace = await _host.CreateWorkspaceAsync();
        var job = await _host.StartAsync("uzun iş", workspace);
        await _llm.WhenEnteredAsync(1).WaitAsync(TimeSpan.FromSeconds(30));
        var before = BackgroundJobTestHost.Snapshot(_host.Repo);

        var result = await _host.Jobs.MergeAsync(job.Id, false);

        Assert.Equal(BackgroundJobActionStatus.InvalidState, result.Status);
        Assert.True(job.Status == AgentTaskStatus.Cancelled, string.Join("\n", job.Logs) + result.Message);
        Assert.Equal(before, BackgroundJobTestHost.Snapshot(_host.Repo));
        Assert.Equal(job.BaseCommit, job.ResultCommit);
    }
}
