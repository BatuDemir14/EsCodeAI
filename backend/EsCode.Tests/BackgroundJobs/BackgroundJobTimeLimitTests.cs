using EsCode.Application.Models;
using EsCode.Application.Services.BackgroundJobs;
using EsCode.Domain.Enums;
using EsCode.Tests.Agent.Regression;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>Per-job wall-clock limit and token budget stop a job cleanly; what it did is kept on its branch.</summary>
public sealed class BackgroundJobTimeLimitTests
{
    [Fact]
    public async Task AJobOverItsWallClockLimit_StopsCleanly()
    {
        var llm = new GateLlm();
        using var host = new BackgroundJobTestHost(llm, new BackgroundJobOptions { WallClockLimitOverride = TimeSpan.FromMilliseconds(400) });
        var workspace = await host.CreateWorkspaceAsync();

        var job = await host.RunToEndAsync("hiç bitmeyen iş", workspace);

        Assert.Equal((AgentTaskStatus.Paused, BackgroundJobRunner.TimeLimitStopReason), (job.Status, job.StopReason));
        Assert.Equal(job.BaseCommit, job.ResultCommit);
        Assert.Contains(job.Logs, l => l.Contains("Süre sınırına", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AJobOverItsTokenBudget_StopsAfterTheRound_AndKeepsItsChanges()
    {
        FuncLlm? llm = null;
        int round = 0;
        llm = new FuncLlm((_, _) =>
        [
            new EsCode.Application.Models.LlmStreamChunk(
                CompletedToolCall: new LlmToolCall("t" + Interlocked.Increment(ref round), "write_file",
                    System.Text.Json.JsonSerializer.Serialize(new { path = $"f{round}.txt", content = "x" })),
                PromptTokens: 20_000,
                CompletionTokens: 10)
        ]);
        using var host = new BackgroundJobTestHost(llm);
        await host.UpdateSettingsAsync(s => s.BackgroundJobTokenBudget = 10_000);
        var workspace = await host.CreateWorkspaceAsync();

        var job = await host.RunToEndAsync("sonsuz yazan iş", workspace);

        Assert.Equal((AgentTaskStatus.Paused, "token_budget"), (job.Status, job.StopReason));
        Assert.Single(job.ModifiedFiles);
        // One working round, then the usual closing call without tools.
        Assert.Equal(2, llm.Requests.Count);
        Assert.Null(llm.Requests[1].Tools);
    }
}
