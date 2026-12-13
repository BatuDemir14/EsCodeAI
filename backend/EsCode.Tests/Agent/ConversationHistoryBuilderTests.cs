using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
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
