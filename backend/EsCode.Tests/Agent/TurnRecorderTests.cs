using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent;

public sealed class TurnRecorderTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private TurnRecorder Recorder => _host.Get<TurnRecorder>();

    private async Task<List<(string Role, string Content)>> PersistedAsync(AgentTurnState state)
    {
        var session = await _host.Get<IChatRepository>().GetSessionAsync(state.Session.Id);
        return session!.Messages.Select(m => (m.Role, m.Content)).ToList();
    }

    [Fact]
    public async Task Completed_PersistsUserAndAssistant_StripsMarkers_AndClosesTheJob()
    {
        var state = await _host.CreateStateAsync("agent", "Create a file");
        state.FullAssistantText.Append("All done.[[PLAN_COMPLETE]]\n\n");
        state.TotalPromptTokens = 100;
        state.TotalCompletionTokens = 20;

        var message = await Recorder.RecordCompletedAsync(state);

        Assert.Equal("All done.", message.Content);
        Assert.Equal(new[] { ("user", "Create a file"), ("assistant", "All done.") }, await PersistedAsync(state));
        Assert.True(state.UserMessagePersisted && state.AssistantMessagePersisted);
        Assert.Equal(AgentTaskStatus.Completed, state.MainJob.Status);
        Assert.Equal(120, state.MainJob.TotalTokens);
        Assert.Equal("All done.", state.MainJob.ResultSummary);
        Assert.Contains(state.MainJob.Logs, l => l.StartsWith("[Telemetry] setup="));
    }

    [Theory]
    [InlineData(true, false, false, AgentTaskStatus.Paused, "[Budget Reached] ")]
    [InlineData(false, true, false, AgentTaskStatus.Paused, "[Loop Stopped] ")]
    [InlineData(false, false, true, AgentTaskStatus.WaitingForApproval, "[Verification Failed] ")]
    public async Task Completed_MapsTurnFlagsToJobStatus(bool budget, bool loop, bool verifyFailed, AgentTaskStatus expected, string summaryPrefix)
    {
        var state = await _host.CreateStateAsync();
        state.FullAssistantText.Append("partial");
        state.BudgetExhausted = budget;
        state.StoppedByLoopGuard = loop;
        state.LastVerificationFailed = verifyFailed;

        await Recorder.RecordCompletedAsync(state);

        Assert.Equal(expected, state.MainJob.Status);
        Assert.StartsWith(summaryPrefix, state.MainJob.ResultSummary);
    }

    [Fact]
    public async Task StreamError_PersistsPartialWork_ButNothingForAnEmptyTurn()
    {
        var empty = await _host.CreateStateAsync();
        var error = new AgentErrorInfo("RateLimit", "Limit doldu.", "{\"error\":{\"code\":429}}");
        await Recorder.RecordStreamErrorAsync(empty, error);
        Assert.Empty(await PersistedAsync(empty));
        Assert.Equal(AgentTaskStatus.Failed, empty.MainJob.Status);
        Assert.Equal("Limit doldu.", empty.MainJob.ResultSummary);
        Assert.DoesNotContain(empty.MainJob.Logs, l => l.Contains("429"));

        var partial = await _host.CreateStateAsync("agent", "Do it");
        partial.FullAssistantText.Append("Started working");
        await Recorder.RecordStreamErrorAsync(partial, error);

        Assert.Equal(
            new[] { ("user", "Do it"), ("assistant", "Started working\n\n*(Hata nedeniyle durdu: Limit doldu.)*") },
            await PersistedAsync(partial));
    }

    [Fact]
    public async Task Cancelled_MarksJobCancelled_AndKeepsPartialAnswer()
    {
        var state = await _host.CreateStateAsync("agent", "Do it");
        state.FullAssistantText.Append("Half an answer");

        await Recorder.RecordCancelledAsync(state);

        Assert.Equal(AgentTaskStatus.Cancelled, state.MainJob.Status);
        Assert.Equal("Half an answer\n\n*(İşlem kullanıcı tarafından durduruldu.)*", (await PersistedAsync(state))[1].Content);
    }

    [Fact]
    public async Task Recovery_WritesAnAssistantMessage_OnlyWhenAUserMessageWouldBeOrphaned()
    {
        await Recorder.RecoverInterruptedTurnAsync(null); // setup failed before a state existed: no-op

        var untouched = await _host.CreateStateAsync();
        await Recorder.RecoverInterruptedTurnAsync(untouched);
        Assert.False(untouched.AssistantMessagePersisted);

        var interrupted = await _host.CreateStateAsync("agent", "Do it");
        await _host.Get<IChatRepository>().AppendMessageAsync(interrupted.UserMessage);
        interrupted.UserMessagePersisted = true;
        interrupted.FullAssistantText.Append("Wrote one file");

        await Recorder.RecoverInterruptedTurnAsync(interrupted);

        var persisted = await PersistedAsync(interrupted);
        Assert.Equal(2, persisted.Count);
        Assert.StartsWith("Wrote one file\n\n*(İşlem beklenmedik şekilde kesildi", persisted[1].Content);
    }

    public void Dispose() => _host.Dispose();
}
