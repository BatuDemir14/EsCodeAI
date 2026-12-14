using EsCode.Application.Models;
using EsCode.Application.Services.BackgroundJobs;
using EsCode.Domain.Enums;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>At most MaxParallelSubAgents jobs run at once; a job stops at its wall-clock limit.</summary>
public sealed class BackgroundJobQueueTests : IDisposable
{
    private readonly GateLlm _llm = new();
    private readonly BackgroundJobTestHost _host;

    public BackgroundJobQueueTests() =>
        _host = new BackgroundJobTestHost(_llm, new BackgroundJobOptions { WallClockLimitOverride = TimeSpan.FromMinutes(5) });

    public void Dispose()
    {
        _llm.Release();
        _host.Dispose();
    }

    [Fact]
    public async Task OverTheLimit_JobsWaitInTheQueue_AndRunWhenASlotFrees()
    {
        await _host.UpdateSettingsAsync(s => s.MaxParallelSubAgents = 1);
        var workspace = await _host.CreateWorkspaceAsync();

        var first = await _host.StartAsync("birinci", workspace);
        var second = await _host.StartAsync("ikinci", workspace);
        await _llm.WhenEnteredAsync(1).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(AgentTaskStatus.Running, first.Status);
        Assert.Equal(AgentTaskStatus.Queued, second.Status);
        Assert.Equal(1, _host.Get<BackgroundJobScheduler>().RunningCount);
        Assert.Equal(1, _llm.Entered);

        _llm.Release();
        await Task.WhenAll(_host.Jobs.WaitForJobAsync(first.Id), _host.Jobs.WaitForJobAsync(second.Id)).WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Equal((AgentTaskStatus.Completed, AgentTaskStatus.Completed), (first.Status, second.Status));
        Assert.Equal(2, _llm.Entered);
    }

    [Fact]
    public async Task AQueuedJob_CanBeCancelledOnItsOwn()
    {
        await _host.UpdateSettingsAsync(s => s.MaxParallelSubAgents = 1);
        var workspace = await _host.CreateWorkspaceAsync();
        var first = await _host.StartAsync("birinci", workspace);
        var second = await _host.StartAsync("ikinci", workspace);
        await _llm.WhenEnteredAsync(1).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(_host.Jobs.Cancel(second.Id));
        await _host.Jobs.WaitForJobAsync(second.Id).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal((AgentTaskStatus.Running, AgentTaskStatus.Cancelled), (first.Status, second.Status));
        Assert.Equal(second.BaseCommit, second.ResultCommit);
    }
}
