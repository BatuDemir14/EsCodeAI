using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent.Compaction;
using EsCode.Domain.Entities;
using static EsCode.Tests.Agent.CompactionTestSupport;

namespace EsCode.Tests.Agent;

/// <summary>Planning and manual compaction on <see cref="ChatCompactor"/> directly.</summary>
public sealed class ChatCompactorTests : IDisposable
{
    private readonly SummaryAwareLlm _llm = new();
    private readonly AgentTestHost _host;
    private readonly IChatCompactor _compactor;
    private readonly AppSettings _settings = new();

    public ChatCompactorTests()
    {
        _host = new AgentTestHost(llmClient: _llm);
        _compactor = _host.Get<IChatCompactor>();
    }

    [Fact]
    public void BelowTheThreshold_NoPlan()
    {
        var session = Session(40, 400); // about 40 x 100 tokens of history

        Assert.Null(_compactor.PlanForTurn(session, fixedTokens: 2000, availableInputBudget: 100_000, _settings));
    }

    [Fact]
    public void AboveTheThreshold_PlansTheOldestMessages_KeepsTheLastSix_AndNeverTheCurrentUserMessage()
    {
        var session = Session(41, 4000); // m40 is the current user message

        var plan = _compactor.PlanForTurn(session, fixedTokens: 2000, availableInputBudget: 40_000, _settings);

        Assert.NotNull(plan);
        Assert.Equal(session.Messages.Take(34).Select(m => m.Id), plan.Range.Messages.Select(m => m.Id));
        Assert.DoesNotContain(session.Messages[^1], plan.Range.Messages);
        Assert.False(plan.Manual);
    }

    [Fact]
    public void ThresholdIsConfigurable()
    {
        var session = Session(41, 4000);
        int historyTokens = 40_000; // roughly; the budget below leaves the request between 50 % and 80 %

        Assert.Null(_compactor.PlanForTurn(session, 2000, historyTokens * 2, new AppSettings { CompactionThresholdPercent = 80 }));
        Assert.NotNull(_compactor.PlanForTurn(session, 2000, historyTokens * 2, new AppSettings { CompactionThresholdPercent = 30 }));
    }

    [Fact]
    public void HistoryThatTheBuilderWouldDrop_IsPlannedEvenBelowTheThreshold()
    {
        // A huge system prompt leaves little room for history: trimming would start long before 80 %... of nothing.
        var session = Session(41, 4000);

        var plan = _compactor.PlanForTurn(session, fixedTokens: 60_000, availableInputBudget: 80_000, new AppSettings { CompactionThresholdPercent = 100 });

        Assert.NotNull(plan);
    }

    [Fact]
    public void TooLittleToSummarise_NoPlan_SoATinyWindowDoesNotSummariseEveryTurn()
    {
        // Over the threshold, but only two short messages lie outside the kept six.
        var session = Session(9, 4000);
        session.Messages[0].Content = "hi";
        session.Messages[1].Content = "hello";

        Assert.Null(_compactor.PlanForTurn(session, fixedTokens: 500, availableInputBudget: 3000, _settings));
    }

    [Fact]
    public void Disabled_NoPlan()
    {
        Assert.Null(_compactor.PlanForTurn(Session(41, 4000), 2000, 40_000, new AppSettings { AutoCompactEnabled = false }));
    }

    [Fact]
    public async Task ManualCompaction_StoresSummary_FlagsMessages_AndEstimatesTheNewContextSize()
    {
        var repository = _host.Get<IChatRepository>();
        var seeded = await SeedSessionAsync(repository, "manual", 20, 2000, _host.Workspace, (i, m) =>
        {
            if (i == 19)
            {
                m.ContextUsedTokens = 12_000;
                m.ContextLimitTokens = 22_000;
            }
        });

        var result = await _compactor.CompactSessionAsync("manual");

        Assert.Equal(ChatCompactionStatus.Compacted, result.Status);
        Assert.Equal(seeded.Take(14).Select(m => m.Id), result.CompactedMessageIds);
        Assert.Equal(22_000, result.ContextLimitTokens);
        Assert.InRange(result.ContextUsedTokens!.Value, 1, 11_999);
        Assert.NotNull(result.Summary!.CompactedAtUtc);

        var stored = (await repository.GetSessionAsync("manual"))!.Messages;
        Assert.Equal(21, stored.Count);
        Assert.All(stored.Take(14), m => Assert.True(m.IsCompacted));
        Assert.Equal(ChatMessage.SummaryRole, stored[14].Role);
        Assert.Equal(result.ContextUsedTokens, stored[14].ContextUsedTokens);
        Assert.All(stored.Skip(15), m => Assert.False(m.IsCompacted));
        Assert.Equal(seeded.Select(m => m.Content), stored.Where(m => m.Role != ChatMessage.SummaryRole).Select(m => m.Content));
    }

    [Fact]
    public async Task SecondManualCompaction_AbsorbsTheFirstSummary_AndKeepsItsFileList()
    {
        var repository = _host.Get<IChatRepository>();
        await SeedSessionAsync(repository, "twice", 16, 1000, _host.Workspace,
            (i, m) => { if (i == 1) m.CreatedDiffs.Add(AgentTestHost.Diff("a.cs")); });
        var first = await _compactor.CompactSessionAsync("twice");
        for (int i = 16; i < 24; i++)
        {
            var message = new ChatMessage { Id = $"twice-m{i}", SessionId = "twice", Role = i % 2 == 0 ? "user" : "assistant", Content = $"later {i}" };
            if (i == 17) message.CreatedDiffs.Add(AgentTestHost.Diff("b.cs"));
            await repository.AppendMessageAsync(message);
        }

        var second = await _compactor.CompactSessionAsync("twice");

        Assert.Equal(10, first.Summary!.CompactedMessageCount);
        Assert.Equal(18, second.Summary!.CompactedMessageCount);
        Assert.Equal(new[] { "a.cs", "b.cs" }, second.Summary.CompactedFiles);
        Assert.Contains(first.Summary.Id, second.CompactedMessageIds!);
        Assert.Contains(first.Summary.Content, _llm.SummaryRequests[1].Messages[1].Content);
        var stored = (await repository.GetSessionAsync("twice"))!.Messages;
        Assert.Equal(26, stored.Count);
        Assert.Single(stored, m => m.Role == ChatMessage.SummaryRole && !m.IsCompacted);
    }

    [Fact]
    public async Task ManualCompaction_OfAShortOrUnknownSession_ChangesNothing()
    {
        await SeedSessionAsync(_host.Get<IChatRepository>(), "short", 6, 200);

        Assert.Equal(ChatCompactionStatus.NothingToCompact, (await _compactor.CompactSessionAsync("short")).Status);
        Assert.Equal(ChatCompactionStatus.SessionNotFound, (await _compactor.CompactSessionAsync("no-such-session")).Status);
        Assert.Empty(_llm.SummaryRequests);
    }

    [Fact]
    public async Task ManualCompaction_WhenTheModelFailsOrReturnsNothing_ReportsFailure_AndLeavesTheSessionAlone()
    {
        var repository = _host.Get<IChatRepository>();
        await SeedSessionAsync(repository, "broken", 20, 500);

        _llm.SummaryText = "   ";
        var empty = await _compactor.CompactSessionAsync("broken");
        _llm.SummaryFailure = new InvalidOperationException("boom");
        var failed = await _compactor.CompactSessionAsync("broken");

        Assert.Equal(ChatCompactionStatus.Failed, empty.Status);
        Assert.Equal(ChatCompactionStatus.Failed, failed.Status);
        Assert.Equal(ChatCompactor.FailedMessage, failed.Message);
        var stored = (await repository.GetSessionAsync("broken"))!.Messages;
        Assert.Equal(20, stored.Count);
        Assert.DoesNotContain(stored, m => m.IsCompacted);
    }

    [Fact]
    public async Task ConcurrentCompactionOfTheSameSession_IsRefusedAsBusy()
    {
        await SeedSessionAsync(_host.Get<IChatRepository>(), "busy", 20, 500);
        _llm.SummaryHangs = true;
        ((ChatCompactor)_compactor).SummaryTimeout = TimeSpan.FromMilliseconds(400);

        var first = _compactor.CompactSessionAsync("busy");
        while (_llm.SummaryRequests.Count == 0) await Task.Delay(10);
        var second = await _compactor.CompactSessionAsync("busy");

        Assert.Equal(ChatCompactionStatus.Busy, second.Status);
        Assert.Equal(ChatCompactionStatus.Failed, (await first).Status); // timed out
    }

    private static ChatSession Session(int messageCount, int charsPerMessage)
    {
        var session = new ChatSession { Id = "plan-" + Guid.NewGuid().ToString("N")[..6] };
        for (int i = 0; i < messageCount; i++)
        {
            session.Messages.Add(new ChatMessage
            {
                Id = $"m{i}",
                SessionId = session.Id,
                Role = i % 2 == 0 ? "user" : "assistant",
                Content = Text($"marker-{i}", charsPerMessage)
            });
        }
        return session;
    }

    public void Dispose() => _host.Dispose();
}
