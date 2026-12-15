using EsCode.Application.Services.Agent.Compaction;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent;

public sealed class CompactionRangeSelectorTests
{
    [Fact]
    public void SixOrFewerMessages_NothingIsSelected()
    {
        var range = CompactionRangeSelector.Select(Conversation("user", "assistant", "user", "assistant", "user", "assistant"));

        Assert.True(range.IsEmpty);
        Assert.Null(range.PreviousSummary);
    }

    [Fact]
    public void LastSixMessages_AreNeverSelected()
    {
        var messages = Conversation(Enumerable.Range(0, 20).Select(i => i % 2 == 0 ? "user" : "assistant").ToArray());

        var range = CompactionRangeSelector.Select(messages);

        Assert.Equal(messages.Take(14).Select(m => m.Id), range.Messages.Select(m => m.Id));
        Assert.DoesNotContain(range.Messages, m => messages.TakeLast(6).Contains(m));
    }

    [Fact]
    public void ToolCallAndItsResult_AreNeverSplit_TheCutMovesBackToTheUserMessage()
    {
        // The plain "keep the last six" cut would fall between the assistant tool call (m7) and its tool result (m8).
        var messages = Conversation(
            "user", "assistant", "user", "assistant", "user", "assistant",
            "user", "assistant", "tool", "assistant", "user", "assistant", "user", "assistant");
        messages[7].ToolCalls.Add(new ToolExecutionRecord { CallId = "call-1", ToolName = "read_file" });

        var range = CompactionRangeSelector.Select(messages);

        // Everything from the user message that started the tool round stays: 8 messages instead of 6.
        Assert.Equal(6, range.Messages.Count);
        Assert.Equal("m5", range.Messages[^1].Id);
        var kept = messages.Skip(range.Messages.Count).ToList();
        Assert.Equal("user", kept[0].Role);
        Assert.Contains(kept, m => m.Id == "m7" && m.ToolCalls.Count == 1);
        Assert.Contains(kept, m => m.Id == "m8" && m.Role == "tool");
    }

    [Fact]
    public void KeptPart_AlwaysStartsWithAUserMessage()
    {
        // user, then a long run of assistant messages (interrupted turns): no cut is possible inside the run.
        var messages = Conversation("user", "assistant", "user", "assistant", "assistant", "assistant", "assistant", "assistant", "assistant", "assistant");

        var range = CompactionRangeSelector.Select(messages);

        Assert.Equal(new[] { "m0", "m1" }, range.Messages.Select(m => m.Id));
    }

    [Fact]
    public void NoUserMessageToCutAt_NothingIsSelected()
    {
        var range = CompactionRangeSelector.Select(Conversation(Enumerable.Repeat("assistant", 12).ToArray()));

        Assert.True(range.IsEmpty);
    }

    [Fact]
    public void AlreadyCompactedMessages_AreSkipped_AndThePreviousSummaryIsReported()
    {
        var messages = Conversation(Enumerable.Range(0, 16).Select(i => i % 2 == 0 ? "user" : "assistant").ToArray());
        foreach (var m in messages.Take(4)) m.IsCompacted = true;
        var summary = new ChatMessage { Id = "sum", Role = ChatMessage.SummaryRole, Content = "old summary", CompactedMessageCount = 4 };
        messages.Insert(4, summary);

        var range = CompactionRangeSelector.Select(messages);

        Assert.Same(summary, range.PreviousSummary);
        Assert.Equal(new[] { "m4", "m5", "m6", "m7", "m8", "m9" }, range.Messages.Select(m => m.Id));
        Assert.DoesNotContain(range.Messages, CompactionRangeSelector.IsSummary);
    }

    [Fact]
    public void SupersededSummary_IsNotThePreviousSummary()
    {
        var messages = Conversation(Enumerable.Range(0, 12).Select(i => i % 2 == 0 ? "user" : "assistant").ToArray());
        messages.Insert(2, new ChatMessage { Id = "old", Role = ChatMessage.SummaryRole, IsCompacted = true });
        messages.Insert(5, new ChatMessage { Id = "current", Role = ChatMessage.SummaryRole });

        Assert.Equal("current", CompactionRangeSelector.Select(messages).PreviousSummary?.Id);
    }

    private static List<ChatMessage> Conversation(params string[] roles) =>
        roles.Select((role, i) => new ChatMessage { Id = $"m{i}", Role = role, Content = $"{role} text {i}" }).ToList();
}
