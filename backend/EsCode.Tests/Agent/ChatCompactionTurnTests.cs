using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent.Compaction;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using static EsCode.Tests.Agent.CompactionTestSupport;

namespace EsCode.Tests.Agent;

/// <summary>Automatic compaction inside real chat turns, against a scripted model (no live model involved).</summary>
public sealed class ChatCompactionTurnTests : IDisposable
{
    private readonly SummaryAwareLlm _llm = new();
    private readonly AgentTestHost _host;

    public ChatCompactionTurnTests()
    {
        _host = new AgentTestHost(llmClient: _llm);
        _llm.TurnAnswer = i => Text($"answer-{i}", 3500);
    }

    [Fact]
    public async Task FortyTurnSession_Compacts_AndTheNextRequestIsSystemPlusSummaryPlusRecentMessages()
    {
        const string sessionId = "forty-turns";
        var history = _host.Get<IConversationHistoryBuilder>();
        var compactedInTurn = new List<int>();
        int inputBudget = 0;

        for (int turn = 1; turn <= 40; turn++)
        {
            var events = await RunTurnAsync(_host, sessionId, Text($"question-{turn}", 1500));

            Assert.DoesNotContain(events, e => e.Type is "error" or "compaction_failed");
            Assert.Equal("done", events[^1].Type);
            Assert.Equal(turn, _llm.TurnRequests.Count); // one model call per turn, summary calls not counted

            var usage = events.Single(e => e.Type == "usage");
            inputBudget = usage.ContextLimitTokens!.Value;
            Assert.InRange(usage.ContextUsedTokens!.Value, 1, inputBudget);
            // The request that was actually sent fits the input budget on every turn.
            Assert.True(history.EstimateMessagesTokens(_llm.TurnRequests[^1].Messages) <= inputBudget);

            if (events.Any(e => e.Type == "compaction"))
            {
                compactedInTurn.Add(turn);
                Assert.Equal("compaction_start", events[events.FindIndex(e => e.Type == "compaction") - 1].Type);

                var sent = _llm.TurnRequests[^1].Messages;
                // system prompt, then the summary (as user-role data plus the fixed reply), then the last six messages and the new one.
                Assert.Equal("system", sent[0].Role);
                Assert.Single(sent, m => m.Role == "system");
                Assert.True(IsSummaryMessage(sent[1]));
                Assert.Equal(PriorMessageFormatter.SummaryAcknowledgement, sent[2].Content);
                Assert.Equal(
                    new[] { "user", "assistant", "user", "assistant", "user", "assistant", "user" },
                    sent.Skip(3).Select(m => m.Role).ToArray());
                AssertRolesAlternate(sent);
                Assert.Contains($"question-{turn} ", sent[^1].Content);
                Assert.Contains($"question-{turn - 1} ", sent[^3].Content);
                Assert.DoesNotContain(sent.Skip(3), m => m.Content.Contains("question-1 ", StringComparison.Ordinal));
            }
        }

        Assert.NotEmpty(compactedInTurn);
        // No loop: a summary is never followed by another one on the next turn, and summary calls stay rare.
        Assert.All(compactedInTurn.Zip(compactedInTurn.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 3));
        Assert.Equal(compactedInTurn.Count, _llm.SummaryRequests.Count);
        Assert.Contains("question-1 ", _llm.SummaryRequests[0].Messages[1].Content);
        Assert.All(_llm.SummaryRequests, r => Assert.Null(r.Tools));
        if (_llm.SummaryRequests.Count > 1)
        {
            Assert.Contains("<previous_summary>", _llm.SummaryRequests[1].Messages[1].Content);
        }

        // Nothing was deleted: all 80 conversation messages are still stored, in order, next to the summaries.
        var stored = (await _host.Get<IChatRepository>().GetSessionAsync(sessionId))!.Messages;
        var conversation = stored.Where(m => m.Role != ChatMessage.SummaryRole).ToList();
        Assert.Equal(80, conversation.Count);
        Assert.Equal(Enumerable.Range(1, 40).Select(i => $"question-{i}"), conversation.Where(m => m.Role == "user").Select(m => m.Content.Split(' ')[0]));
        Assert.Equal(compactedInTurn.Count, stored.Count(m => m.Role == ChatMessage.SummaryRole));
        var current = Assert.Single(stored, m => m.Role == ChatMessage.SummaryRole && !m.IsCompacted);
        Assert.Equal(conversation.Count(m => m.IsCompacted), current.CompactedMessageCount);
        // The live summary sits right after the block it replaced; everything after it is still sent to the model.
        int at = stored.IndexOf(current);
        Assert.All(stored.Take(at), m => Assert.True(m.IsCompacted));
        Assert.All(stored.Skip(at + 1), m => Assert.False(m.IsCompacted));
    }

    [Fact]
    public async Task AfterCompaction_TheModelStillGetsTheNamesOfFilesChangedInTheSummarisedPart()
    {
        // The scripted summary text names no file, so the paths can only come from the stored diffs.
        await SeedSessionAsync(_host.Get<IChatRepository>(), "files", 30, 4000, _host.Workspace, (i, m) =>
        {
            if (i == 3) m.CreatedDiffs.Add(AgentTestHost.Diff("src/orders/OrderService.cs"));
            if (i == 5) m.CreatedDiffs.Add(AgentTestHost.Diff("src/orders/OrderRepository.cs"));
        });

        var events = await RunTurnAsync(_host, "files", "Which files did we change so far?");

        var compaction = events.Single(e => e.Type == "compaction").Compaction!;
        Assert.Equal(new[] { "src/orders/OrderService.cs", "src/orders/OrderRepository.cs" }, compaction.Summary!.CompactedFiles);
        var summaryMessage = _llm.TurnRequests.Single().Messages[1];
        Assert.True(IsSummaryMessage(summaryMessage));
        Assert.Contains("src/orders/OrderService.cs", summaryMessage.Content);
        Assert.Contains("src/orders/OrderRepository.cs", summaryMessage.Content);
        // The paths are rendered by code from the stored diffs, outside the model-written block.
        Assert.DoesNotContain("src/orders", compaction.Summary.Content);
        Assert.True(summaryMessage.Content.IndexOf("</conversation_summary>", StringComparison.Ordinal)
            < summaryMessage.Content.IndexOf("src/orders/OrderService.cs", StringComparison.Ordinal));
        Assert.Contains("## User goal", summaryMessage.Content);
        Assert.DoesNotContain(_llm.TurnRequests.Single().Messages, m => m.Content.Contains("marker-3 ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CompactionEvent_CarriesTheStoredSummary_ItsUsage_AndTheReplacedMessageIds()
    {
        var seeded = await SeedSessionAsync(_host.Get<IChatRepository>(), "event", 30, 4000, _host.Workspace);

        var events = await RunTurnAsync(_host, "event", "continue");

        var result = events.Single(e => e.Type == "compaction").Compaction!;
        Assert.Equal(ChatCompactionStatus.Compacted, result.Status);
        Assert.Equal(seeded.Take(24).Select(m => m.Id), result.CompactedMessageIds);
        Assert.Equal(ChatMessage.SummaryRole, result.Summary!.Role);
        Assert.Equal(24, result.Summary.CompactedMessageCount);
        Assert.Equal(900, result.Summary.PromptTokens);
        Assert.Equal(120, result.Summary.CompletionTokens);
        Assert.Equal(ModelId, result.Summary.ModelId);
        Assert.Null(result.Summary.EstimatedCostUsd); // the mock model has no price

        // The turn's own usage does not double count the summary call: it is on the summary message only.
        var stored = (await _host.Get<IChatRepository>().GetSessionAsync("event"))!.Messages;
        var assistant = stored[^1];
        Assert.Equal("assistant", assistant.Role);
        Assert.Equal(events.Single(e => e.Type == "usage").PromptTokens, assistant.PromptTokens);
        Assert.Equal(assistant.ContextUsedTokens, events.Single(e => e.Type == "usage").ContextUsedTokens);
        Assert.True(assistant.ContextLimitTokens > 0);
        Assert.True(seeded[23].CreatedAtUtc < stored.Single(m => m.Role == ChatMessage.SummaryRole).CreatedAtUtc);
        Assert.Equal(25, stored.FindIndex(m => m.Role == "user" && !m.IsCompacted)); // 24 compacted + summary
    }

    [Fact]
    public async Task SummaryCallFails_TheTurnContinuesWithTrimming_AndNothingIsMarkedCompacted()
    {
        await SeedSessionAsync(_host.Get<IChatRepository>(), "fail", 60, 7000, _host.Workspace);
        _llm.SummaryFailure = new HttpRequestException("summary endpoint is down");

        var events = await RunTurnAsync(_host, "fail", "keep going");

        Assert.Equal(new[] { "compaction_start", "compaction_failed" },
            events.Where(e => e.Type.StartsWith("compaction", StringComparison.Ordinal)).Select(e => e.Type).ToArray());
        Assert.Equal(ChatCompactor.FailedMessage, events.Single(e => e.Type == "compaction_failed").Text);
        Assert.DoesNotContain(events, e => e.Type == "error");
        Assert.Equal("done", events[^1].Type);

        // Fallback: the old trimming dropped the oldest messages and said so; the request still fits.
        var sent = _llm.TurnRequests.Single().Messages;
        Assert.DoesNotContain(sent, IsSummaryMessage);
        Assert.Contains(sent, m => m.Role == "system" && m.Content.Contains("older message(s) compacted to fit token budget", StringComparison.Ordinal));
        Assert.EndsWith("keep going", sent[^1].Content);
        int budget = events.Single(e => e.Type == "usage").ContextLimitTokens!.Value;
        Assert.True(_host.Get<IConversationHistoryBuilder>().EstimateMessagesTokens(sent) <= budget);

        var stored = (await _host.Get<IChatRepository>().GetSessionAsync("fail"))!.Messages;
        Assert.Equal(62, stored.Count);
        Assert.DoesNotContain(stored, m => m.IsCompacted || m.Role == ChatMessage.SummaryRole);

        var log = await _host.Get<IAuditRepository>().GetRecentLogsAsync();
        Assert.Contains(log, l => l.Category == "Compaction" && l.Action == "SummaryFailed" && l.Details.Contains("summary endpoint is down"));
    }

    [Fact]
    public async Task FailedSummary_IsNotRetriedOnTheVeryNextTurn_ButIsOnceTheSessionHasGrown()
    {
        await SeedSessionAsync(_host.Get<IChatRepository>(), "backoff", 60, 7000, _host.Workspace);
        _llm.SummaryFailure = new HttpRequestException("down");

        await RunTurnAsync(_host, "backoff", "turn one");
        var second = await RunTurnAsync(_host, "backoff", "turn two");

        Assert.Single(_llm.SummaryRequests);
        Assert.DoesNotContain(second, e => e.Type.StartsWith("compaction", StringComparison.Ordinal));
        Assert.Equal("done", second[^1].Type);

        _llm.SummaryFailure = null;
        var third = await RunTurnAsync(_host, "backoff", "turn three");

        Assert.Equal(2, _llm.SummaryRequests.Count);
        Assert.Contains(third, e => e.Type == "compaction");
    }

    [Fact]
    public async Task SummaryCallTimesOut_TheTurnContinuesWithTrimming()
    {
        await SeedSessionAsync(_host.Get<IChatRepository>(), "timeout", 60, 7000, _host.Workspace);
        _llm.SummaryHangs = true;
        ((ChatCompactor)_host.Get<IChatCompactor>()).SummaryTimeout = TimeSpan.FromMilliseconds(150);

        var events = await RunTurnAsync(_host, "timeout", "keep going");

        Assert.Contains(events, e => e.Type == "compaction_failed");
        Assert.DoesNotContain(events, e => e.Type == "error");
        Assert.Equal("done", events[^1].Type);
        Assert.Single(_llm.TurnRequests);
        var log = await _host.Get<IAuditRepository>().GetRecentLogsAsync();
        Assert.Contains(log, l => l.Action == "SummaryFailed" && l.Details.Contains("timed out"));
    }

    [Fact]
    public async Task UserStopsDuringTheSummaryCall_TheTurnEndsCancelled_WithoutChangingTheSession()
    {
        await SeedSessionAsync(_host.Get<IChatRepository>(), "stop", 60, 7000, _host.Workspace);
        _llm.SummaryHangs = true;
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        var events = await RunTurnAsync(_host, "stop", "keep going", cts.Token);

        Assert.Contains(events, e => e.Type == "compaction_start");
        Assert.DoesNotContain(events, e => e.Type is "compaction" or "compaction_failed" or "error" or "done");
        Assert.Equal(AgentTaskStatus.Cancelled, events.Last(e => e.Type == "subagent").SubAgent!.Status);
        Assert.Empty(_llm.TurnRequests);
        var stored = (await _host.Get<IChatRepository>().GetSessionAsync("stop"))!.Messages;
        Assert.Equal(60, stored.Count);
        Assert.DoesNotContain(stored, m => m.IsCompacted);
    }

    [Fact]
    public async Task SmallSession_UnderTheThreshold_MakesNoSummaryCall()
    {
        await SeedSessionAsync(_host.Get<IChatRepository>(), "small", 12, 400, _host.Workspace);

        var events = await RunTurnAsync(_host, "small", "continue");

        Assert.Empty(_llm.SummaryRequests);
        Assert.DoesNotContain(events, e => e.Type.StartsWith("compaction", StringComparison.Ordinal));
        Assert.Equal(14, _llm.TurnRequests.Single().Messages.Count); // system + 12 prior + current user
    }

    [Fact]
    public async Task AutoCompactDisabled_FallsBackToTrimmingOnly()
    {
        var settingsService = _host.Get<ISettingsService>();
        var settings = await settingsService.GetSettingsAsync();
        settings.AutoCompactEnabled = false;
        await settingsService.SaveSettingsAsync(settings);
        await SeedSessionAsync(_host.Get<IChatRepository>(), "off", 60, 7000, _host.Workspace);

        var events = await RunTurnAsync(_host, "off", "continue");

        Assert.Empty(_llm.SummaryRequests);
        Assert.Equal("done", events[^1].Type);
    }

    [Fact]
    public async Task DedicatedSummaryModelFromSettings_MakesTheSummaryCall_AndItsPriceIsUsedForTheCost()
    {
        var settingsService = _host.Get<ISettingsService>();
        var provider = (await settingsService.GetProviderAsync(ProviderId))!;
        provider.Models.Add(new LlmModelInfo
        {
            Id = "cheap-summariser",
            ProviderId = ProviderId,
            ContextWindow = 64000,
            MaxOutputTokens = 4096,
            InputPricePerMTok = 1m,
            OutputPricePerMTok = 5m
        });
        await settingsService.SaveProviderAsync(provider, null);
        var settings = await settingsService.GetSettingsAsync();
        settings.CompactionProviderId = ProviderId;
        settings.CompactionModelId = "cheap-summariser";
        await settingsService.SaveSettingsAsync(settings);
        await SeedSessionAsync(_host.Get<IChatRepository>(), "cheap", 30, 4000, _host.Workspace);

        var events = await RunTurnAsync(_host, "cheap", "continue");

        Assert.Equal("cheap-summariser", _llm.SummaryRequests.Single().ModelId);
        Assert.Equal(ModelId, _llm.TurnRequests.Single().ModelId);
        var summary = events.Single(e => e.Type == "compaction").Compaction!.Summary!;
        Assert.Equal("cheap-summariser", summary.ModelId);
        Assert.Equal(0.0015m, summary.EstimatedCostUsd); // 900 in at $1/MTok + 120 out at $5/MTok
    }

    public void Dispose() => _host.Dispose();
}
