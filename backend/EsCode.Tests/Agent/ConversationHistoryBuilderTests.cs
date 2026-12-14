using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Application.Services.Agent.Compaction;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent;

public sealed class ConversationHistoryBuilderTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private readonly ConversationHistoryBuilder _builder;

    public ConversationHistoryBuilderTests()
    {
        _builder = new ConversationHistoryBuilder(new FourCharsPerTokenEngine(), _host.Get<IWorkspaceService>());
    }

    [Fact]
    public async Task UnderBudget_WholeHistoryIsSent_InOrder()
    {
        var session = Session(("user", "first question"), ("assistant", "first answer"), ("user", "second question"),
            ("assistant", "second answer"), ("user", "LATEST PROMPT"));

        var messages = await _builder.BuildAsync(session, _host.Workspace, "SYSTEM", "ctx-block", string.Empty, 20000, false);

        Assert.Equal(
            new[] { "system", "user", "assistant", "user", "assistant", "user" },
            messages.Select(m => m.Role).ToArray());
        Assert.Equal("SYSTEM", messages[0].Content);
        Assert.Equal("first question", messages[1].Content);
        Assert.Equal("second answer", messages[4].Content);
        Assert.Contains("<workspace_context>", messages[5].Content);
        Assert.EndsWith("LATEST PROMPT", messages[5].Content);
    }

    [Fact]
    public async Task OverBudget_OldestMessagesAreDropped_AndSummarised()
    {
        var turns = Enumerable.Range(0, 10)
            .Select(i => (i % 2 == 0 ? "user" : "assistant", $"m{i}:" + new string('x', 2000)))
            .Append(("user", "LATEST PROMPT"))
            .ToArray();

        var messages = await _builder.BuildAsync(Session(turns), _host.Workspace, "SYSTEM", string.Empty, string.Empty, 2000, false);

        Assert.Equal("system", messages[0].Role);
        Assert.Contains("8 older message(s) compacted", messages[1].Content);
        Assert.Equal(5, messages.Count); // system + summary + two newest prior messages + latest user
        Assert.StartsWith("m8:", messages[2].Content);
        Assert.StartsWith("m9:", messages[3].Content);
        Assert.DoesNotContain(messages, m => m.Content.StartsWith("m0:") || m.Content.StartsWith("m7:"));
    }

    [Fact]
    public async Task LastUserMessage_IsAlwaysKept_EvenWithATinyBudget()
    {
        var turns = Enumerable.Range(0, 6)
            .Select(i => (i % 2 == 0 ? "user" : "assistant", new string('y', 8000)))
            .Append(("user", "LATEST PROMPT MUST SURVIVE"))
            .ToArray();

        var messages = await _builder.BuildAsync(Session(turns), _host.Workspace, "SYSTEM", string.Empty, string.Empty, 10, false);

        Assert.Equal("user", messages[^1].Role);
        Assert.Equal("LATEST PROMPT MUST SURVIVE", messages[^1].Content);
        Assert.Equal("SYSTEM", messages[0].Content);
    }

    [Fact]
    public async Task ApprovedPlanExecution_ReplacesPlanDraftWithAStub()
    {
        var session = Session(("user", "design it"), ("assistant", "# Long plan draft"), ("user", "build it"));
        session.Messages[1].ModeId = "plan";

        var messages = await _builder.BuildAsync(session, _host.Workspace, "SYSTEM", string.Empty, string.Empty, 20000, true);

        Assert.Equal("[Drafted implementation plan; user approved execution.]", messages[2].Content);
        Assert.DoesNotContain(messages, m => m.Content.Contains("Long plan draft"));
    }

    [Fact]
    public async Task FilesTouchedEarlierInSession_AreAttachedFromDisk()
    {
        _host.WriteFile("src/app.js", "console.log('current');");
        var session = Session(("user", "create app"), ("assistant", "done"), ("user", "now extend it"));
        session.Messages[1].CreatedDiffs.Add(AgentTestHost.Diff("src/app.js"));

        var messages = await _builder.BuildAsync(session, _host.Workspace, "SYSTEM", string.Empty, "sub-agent brief", 20000, false);

        Assert.Contains("[Files created/updated in this turn: src/app.js (+1/-0)]", messages[2].Content);
        Assert.Contains("<session_files_context>", messages[^1].Content);
        Assert.Contains("console.log('current');", messages[^1].Content);
        Assert.Contains("<parallel_subagents_report>", messages[^1].Content);
    }

    [Fact]
    public async Task CompactedMessages_AreNotSent_TheSummaryReplacesThem()
    {
        var session = Session(("user", "old question"), ("assistant", "old answer"), ("user", "recent question"),
            ("assistant", "recent answer"), ("user", "LATEST PROMPT"));
        session.Messages[0].IsCompacted = true;
        session.Messages[1].IsCompacted = true;
        session.Messages.Insert(2, new ChatMessage
        {
            SessionId = "s1",
            Role = ChatMessage.SummaryRole,
            Content = "## User goal\n- ship it",
            CompactedMessageCount = 2
        });

        var messages = await _builder.BuildAsync(session, _host.Workspace, "SYSTEM", string.Empty, string.Empty, 20000, false, systemPromptStableLength: 3);

        Assert.Equal(new[] { "system", "user", "assistant", "user", "assistant", "user" }, messages.Select(m => m.Role).ToArray());
        Assert.StartsWith("[Summary of the earlier part of this conversation. It replaces 2 older message(s)", messages[1].Content);
        Assert.EndsWith("<conversation_summary>\n## User goal\n- ship it\n</conversation_summary>", messages[1].Content);
        Assert.Equal(PriorMessageFormatter.SummaryAcknowledgement, messages[2].Content);
        Assert.Equal("recent question", messages[3].Content);
        Assert.Equal("LATEST PROMPT", messages[5].Content);
        Assert.DoesNotContain(messages, m => m.Content.Contains("old question") || m.Content.Contains("old answer"));
        // Cache layout is unchanged: stable system prefix, and the last prior message closes the history prefix.
        Assert.Equal(3, messages[0].CacheablePrefixLength);
        Assert.True(messages[4].CacheBreakpoint);
        Assert.False(messages[1].CacheBreakpoint);
    }

    [Fact]
    public async Task SupersededSummary_IsNotSent_OnlyTheCurrentOne()
    {
        var session = Session(("user", "q1"), ("assistant", "a1"), ("user", "q2"), ("assistant", "a2"), ("user", "LATEST"));
        foreach (var m in session.Messages.Take(2)) m.IsCompacted = true;
        session.Messages.Insert(1, new ChatMessage { Role = ChatMessage.SummaryRole, Content = "FIRST SUMMARY", IsCompacted = true });
        session.Messages.Insert(3, new ChatMessage { Role = ChatMessage.SummaryRole, Content = "SECOND SUMMARY", CompactedMessageCount = 2 });

        var messages = await _builder.BuildAsync(session, _host.Workspace, "SYSTEM", string.Empty, string.Empty, 20000, false);

        Assert.Single(messages, m => m.Content.Contains("SECOND SUMMARY"));
        Assert.DoesNotContain(messages, m => m.Content.Contains("FIRST SUMMARY"));
        Assert.Equal(new[] { "system", "user", "assistant", "user", "assistant", "user" }, messages.Select(m => m.Role).ToArray());
    }

    [Fact]
    public async Task SummaryAndLatestUserMessage_SurviveATinyBudget()
    {
        var session = Session(("user", "old"), ("assistant", "old"), ("user", new string('y', 8000)),
            ("assistant", new string('z', 8000)), ("user", "LATEST PROMPT MUST SURVIVE"));
        session.Messages[0].IsCompacted = true;
        session.Messages[1].IsCompacted = true;
        session.Messages.Insert(2, new ChatMessage { Role = ChatMessage.SummaryRole, Content = "SUMMARY MUST SURVIVE", CompactedMessageCount = 2 });

        var messages = await _builder.BuildAsync(session, _host.Workspace, "SYSTEM", string.Empty, string.Empty, 10, false);

        Assert.Contains(messages, m => m.Role == "user" && m.Content.Contains("SUMMARY MUST SURVIVE"));
        Assert.Equal("LATEST PROMPT MUST SURVIVE", messages[^1].Content);
    }

    [Fact]
    public async Task FilesChangedInCompactedMessages_AreStillAttachedFromDisk()
    {
        _host.WriteFile("src/app.js", "console.log('current');");
        var session = Session(("user", "create app"), ("assistant", "done"), ("user", "now extend it"));
        session.Messages[1].CreatedDiffs.Add(AgentTestHost.Diff("src/app.js"));
        session.Messages[0].IsCompacted = true;
        session.Messages[1].IsCompacted = true;
        session.Messages.Insert(2, new ChatMessage { Role = ChatMessage.SummaryRole, Content = "summary", CompactedMessageCount = 2 });

        var messages = await _builder.BuildAsync(session, _host.Workspace, "SYSTEM", string.Empty, string.Empty, 20000, false);

        Assert.Contains("console.log('current');", messages[^1].Content);
    }

    [Fact]
    public void EnforceHardInputBudget_ShrinksToolOutput_AndKeepsSystemAndNewestMessages()
    {
        var messages = new List<LlmChatMessage>
        {
            new("system", "SYSTEM"),
            new("user", "old question " + new string('a', 4000)),
            new("assistant", "old answer " + new string('b', 4000)),
            new("user", "CURRENT PROMPT"),
            new("assistant", string.Empty, ToolCalls: new List<LlmToolCall> { new("c1", "read_file", "{}") }),
            new("tool", new string('t', 40000), ToolCallId: "c1", Name: "read_file")
        };

        _builder.EnforceHardInputBudget(messages, protectedPrefixCount: 4, availableInputBudget: 1500);

        Assert.Equal("SYSTEM", messages[0].Content);
        Assert.Contains(messages, m => m.Content == "CURRENT PROMPT");
        Assert.Equal("tool", messages[^1].Role);
        Assert.True(messages[^1].Content.Length < 40000);
        Assert.True(_builder.EstimateMessagesTokens(messages) <= 1500);
        Assert.DoesNotContain(messages, m => m.Content.StartsWith("old question"));
    }

    [Fact]
    public void EnforceHardInputBudget_UnderHeavyPressure_NeverSeparatesAToolCallFromItsResult()
    {
        var messages = new List<LlmChatMessage>
        {
            new("system", "SYSTEM"),
            new("user", PriorMessageFormatter.FormatSummary(new ChatMessage { Content = new string('s', 2000), CompactedMessageCount = 8 })),
            new("assistant", PriorMessageFormatter.SummaryAcknowledgement),
            new("user", "old question " + new string('a', 6000)),
            new("assistant", "old answer " + new string('b', 6000)),
            new("user", "CURRENT PROMPT")
        };
        int protectedPrefix = messages.Count;
        for (int round = 0; round < 6; round++)
        {
            messages.Add(new LlmChatMessage("assistant", string.Empty, ToolCalls: new List<LlmToolCall>
            {
                new($"c{round}a", "read_file", "{}"),
                new($"c{round}b", "search_code", "{}")
            }));
            messages.Add(new LlmChatMessage("tool", new string('t', 30000), ToolCallId: $"c{round}a", Name: "read_file"));
            messages.Add(new LlmChatMessage("tool", new string('u', 30000), ToolCallId: $"c{round}b", Name: "search_code"));
        }

        _builder.EnforceHardInputBudget(messages, protectedPrefix, availableInputBudget: 3000);

        Assert.Contains(messages, m => m.Content == "CURRENT PROMPT");
        var callIds = messages.Where(m => m.ToolCalls is not null).SelectMany(m => m.ToolCalls!).Select(c => c.Id).ToList();
        var resultIds = messages.Where(m => m.Role == "tool").Select(m => m.ToolCallId!).ToList();
        Assert.Equal(12, callIds.Count);
        Assert.Equal(callIds, resultIds); // every call still has its result, in the same order
        // The summary is only ever dropped together with the fixed reply that follows it.
        Assert.Equal(
            messages.Any(m => PriorMessageFormatter.IsSummaryText(m.Content)),
            messages.Any(m => m.Content == PriorMessageFormatter.SummaryAcknowledgement));
        for (int i = 0; i < messages.Count; i++)
        {
            if (messages[i].Role != "tool") continue;
            var owner = messages.Take(i).Last(m => m.ToolCalls is not null);
            Assert.Contains(owner.ToolCalls!, c => c.Id == messages[i].ToolCallId);
        }
    }

    private static ChatSession Session(params (string Role, string Content)[] turns)
    {
        var session = new ChatSession { Id = "s1" };
        foreach (var (role, content) in turns)
        {
            session.Messages.Add(new ChatMessage { SessionId = "s1", Role = role, Content = content });
        }
        return session;
    }

    public void Dispose() => _host.Dispose();

    /// <summary>Deterministic token model: 4 characters per token.</summary>
    private sealed class FourCharsPerTokenEngine : IContextEngine
    {
        public Task<(string EnrichedContextBlock, List<string> ResolvedRefs)> BuildContextAsync(
            string workspaceRoot, string userPrompt, string? activeFilePath, string? activeFileContent,
            string? selectedCode, List<string>? attachedFiles, int maxContextTokens = 12000, CancellationToken ct = default) =>
            Task.FromResult((string.Empty, new List<string>()));

        public int EstimateTokens(string text) => string.IsNullOrEmpty(text) ? 0 : (text.Length + 3) / 4;

        public string TruncateToTokenBudget(string text, int maxTokens) =>
            text.Length <= maxTokens * 4 ? text : text[..(maxTokens * 4)];
    }
}
