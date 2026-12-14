using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent;

/// <summary>Seeding and turn helpers shared by the chat compaction tests.</summary>
public static class CompactionTestSupport
{
    public const string ProviderId = "local-lmstudio";
    public const string ModelId = "mock-model";

    /// <summary>Roughly <paramref name="chars"/> characters of prose that starts with a unique marker.</summary>
    public static string Text(string marker, int chars) =>
        marker + " " + string.Concat(Enumerable.Repeat("the quick brown fox jumps over the lazy dog ", Math.Max(1, chars / 44)));

    /// <summary>Stores alternating user/assistant messages <c>m0..mN</c>, one second apart, oldest first.</summary>
    public static async Task<List<ChatMessage>> SeedSessionAsync(
        IChatRepository repository,
        string sessionId,
        int messageCount,
        int charsPerMessage,
        string workspace = "",
        Action<int, ChatMessage>? customize = null)
    {
        await repository.CreateOrUpdateSessionAsync(new ChatSession
        {
            Id = sessionId,
            Title = "Seeded",
            WorkspacePath = workspace,
            ProviderId = ProviderId,
            ModelId = ModelId
        });

        var start = DateTime.UtcNow.AddHours(-1);
        var messages = new List<ChatMessage>();
        for (int i = 0; i < messageCount; i++)
        {
            var message = new ChatMessage
            {
                Id = $"{sessionId}-m{i}",
                SessionId = sessionId,
                Role = i % 2 == 0 ? "user" : "assistant",
                Content = Text($"marker-{i}", charsPerMessage),
                CreatedAtUtc = start.AddSeconds(i)
            };
            customize?.Invoke(i, message);
            await repository.AppendMessageAsync(message);
            messages.Add(message);
        }
        return messages;
    }

    public static async Task<List<AgentStreamEvent>> RunTurnAsync(AgentTestHost host, string sessionId, string prompt, CancellationToken ct = default)
    {
        var events = new List<AgentStreamEvent>();
        await foreach (var evt in host.Get<IAgentOrchestrator>().RunChatTurnAsync(
            new ChatTurnRequest(sessionId, prompt, "ask", ProviderId, ModelId, host.Workspace), ct))
        {
            events.Add(evt);
        }
        return events;
    }

    public static bool IsSummaryMessage(LlmChatMessage message) =>
        message.Role == "user" && message.Content.Contains("<conversation_summary>", StringComparison.Ordinal);

    /// <summary>System messages first, then strictly alternating user/assistant turns that end with the user.</summary>
    public static void AssertRolesAlternate(IReadOnlyList<LlmChatMessage> messages)
    {
        var conversation = messages.SkipWhile(m => m.Role == "system").ToList();
        Assert.DoesNotContain(conversation, m => m.Role == "system");
        Assert.Equal("user", conversation[0].Role);
        Assert.Equal("user", conversation[^1].Role);
        for (int i = 1; i < conversation.Count; i++)
        {
            Assert.NotEqual(conversation[i - 1].Role, conversation[i].Role);
        }
    }
}
