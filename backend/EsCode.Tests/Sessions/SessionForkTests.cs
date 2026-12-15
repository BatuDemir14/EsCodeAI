using EsCode.Application.Models;
using EsCode.Application.Models.Observability;
using EsCode.Application.Services.Agent.Todos;
using EsCode.Application.Services.Sessions;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Persistence;
using EsCode.Tests.Persistence;

namespace EsCode.Tests.Sessions;

/// <summary>
/// Forking a chat from a user message (issue #60): the fork holds copies of the messages before it, with the
/// compaction state and to-do list as they stood there; the original, its traces and its checkpoints are untouched.
/// </summary>
public sealed class SessionForkTests : IDisposable
{
    private const string Original = "orig";
    private readonly TempDatabase _temp = new();
    private readonly SqliteConnectionFactory _db;
    private readonly ChatSessionRepository _repo;
    private readonly ChatSessionForker _forker;

    public SessionForkTests()
    {
        _db = _temp.CreateInitialized();
        _repo = new ChatSessionRepository(_db);
        _forker = new ChatSessionForker(_repo);
    }

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// u0 a1 u2 a3(compacted) S(summary of u0..a3) u4 a5(todos: one) u6 a7(todos: one, two). u0..a3 are compacted.
    /// </summary>
    private async Task<List<ChatMessage>> SeedAsync()
    {
        await _repo.CreateOrUpdateSessionAsync(new ChatSession
        {
            Id = Original,
            Title = "Ödeme servisi",
            WorkspacePath = "/work/shop",
            WorkspaceId = "ws-1",
            ActiveModeId = "agent",
            PermissionMode = PermissionModes.AcceptEdits,
            ProviderId = "p",
            ModelId = "m"
        });
        var start = DateTime.UtcNow.AddHours(-1);
        var list = new List<ChatMessage>();
        void Add(string id, string role, bool compacted = false, List<TodoItem>? todos = null)
        {
            list.Add(new ChatMessage
            {
                Id = id,
                SessionId = Original,
                Role = role,
                Content = "text of " + id,
                IsCompacted = compacted,
                Todos = todos,
                CreatedAtUtc = start.AddSeconds(list.Count)
            });
        }

        Add("u0", "user", compacted: true);
        Add("a1", "assistant", compacted: true);
        Add("u2", "user", compacted: true);
        Add("a3", "assistant", compacted: true);
        Add("S", ChatMessage.SummaryRole);
        Add("u4", "user");
        Add("a5", "assistant", todos: [new TodoItem { Id = "1", Content = "one" }]);
        Add("u6", "user");
        Add("a7", "assistant", todos: [new TodoItem { Id = "1", Content = "one" }, new TodoItem { Id = "2", Content = "two" }]);
        list[4].CompactedMessageCount = 4;
        foreach (var message in list) await _repo.AppendMessageAsync(message);
        return list;
    }

    [Fact]
    public async Task Fork_CopiesTheMessagesBeforeTheUserMessage_AndHandsThatMessageBackAsThePrompt()
    {
        await SeedAsync();

        var result = await _forker.ForkAsync(Original, "u6");

        Assert.Equal(ChatForkStatus.Forked, result.Status);
        Assert.Equal("text of u6", result.Prompt);
        var fork = (await _repo.GetSessionAsync(result.Session!.Id))!;
        Assert.NotEqual(Original, fork.Id);
        Assert.Equal(["text of u0", "text of a1", "text of u2", "text of a3", "text of S", "text of u4", "text of a5"],
            fork.Messages.Select(m => m.Content));
        Assert.All(fork.Messages, m => Assert.Equal(fork.Id, m.SessionId));
        Assert.Empty(fork.Messages.Select(m => m.Id).Intersect(["u0", "a1", "u2", "a3", "S", "u4", "a5"]));
        Assert.Equal("Ödeme servisi (dal)", fork.Title);
        Assert.Equal(Original, fork.ForkedFromSessionId);
        Assert.False(fork.IsPinned);
    }

    [Fact]
    public async Task Fork_CarriesWorkspaceModeAndPermissionMode()
    {
        await SeedAsync();

        var fork = (await _repo.GetSessionAsync((await _forker.ForkAsync(Original, "u4")).Session!.Id))!;

        Assert.Equal(PermissionModes.AcceptEdits, fork.PermissionMode);
        Assert.Equal("/work/shop", fork.WorkspacePath);
        Assert.Equal("ws-1", fork.WorkspaceId);
        Assert.Equal("agent", fork.ActiveModeId);
        Assert.Equal(("p", "m"), (fork.ProviderId, fork.ModelId));
    }

    [Fact]
    public async Task Fork_AfterTheSummary_KeepsTheCompactionState()
    {
        await SeedAsync();

        var fork = (await _repo.GetSessionAsync((await _forker.ForkAsync(Original, "u6")).Session!.Id))!;

        Assert.Equal([true, true, true, true, false, false, false], fork.Messages.Select(m => m.IsCompacted));
        var summary = Assert.Single(fork.Messages, m => m.Role == ChatMessage.SummaryRole);
        Assert.Equal(4, summary.CompactedMessageCount);
    }

    [Fact]
    public async Task Fork_InsideTheCompactedPart_UnflagsTheCopies_AndLeavesTheOriginalCompacted()
    {
        await SeedAsync();

        var fork = (await _repo.GetSessionAsync((await _forker.ForkAsync(Original, "u2")).Session!.Id))!;

        // The summary lies after the cut, so nothing would represent u0/a1: they go to the model verbatim again.
        Assert.Equal(["text of u0", "text of a1"], fork.Messages.Select(m => m.Content));
        Assert.All(fork.Messages, m => Assert.False(m.IsCompacted));
        var original = (await _repo.GetSessionAsync(Original))!;
        Assert.Equal(4, original.Messages.Count(m => m.IsCompacted));
    }

    [Fact]
    public async Task Fork_CarriesTheToDoListAsItStoodAtTheCut()
    {
        await SeedAsync();

        var atU6 = (await _repo.GetSessionAsync((await _forker.ForkAsync(Original, "u6")).Session!.Id))!;
        var atU4 = (await _repo.GetSessionAsync((await _forker.ForkAsync(Original, "u4")).Session!.Id))!;

        Assert.Equal(["one"], TodoListText.CurrentList(atU6.Messages)!.Select(t => t.Content));
        Assert.Null(TodoListText.CurrentList(atU4.Messages));
        Assert.Equal(["one", "two"], TodoListText.CurrentList((await _repo.GetSessionAsync(Original))!.Messages)!.Select(t => t.Content));
    }

    [Fact]
    public async Task Fork_LeavesTheOriginalUnchanged_EvenWhenTheForkGetsNewMessages()
    {
        var seeded = await SeedAsync();
        var before = (await _repo.GetSessionAsync(Original))!;

        var forkId = (await _forker.ForkAsync(Original, "u4")).Session!.Id;
        await _repo.AppendMessageAsync(new ChatMessage { SessionId = forkId, Content = "only in the fork" });
        await _repo.RenameSessionAsync(forkId, "Başka ad");

        var after = (await _repo.GetSessionAsync(Original))!;
        Assert.Equal(seeded.Select(m => (m.Id, m.Content, m.IsCompacted)), after.Messages.Select(m => (m.Id, m.Content, m.IsCompacted)));
        Assert.Equal(before.Title, after.Title);
        Assert.Equal(before.UpdatedAtUtc, after.UpdatedAtUtc);
        Assert.Null(after.ForkedFromSessionId);
    }

    [Fact]
    public async Task Fork_DoesNotShareTurnTraces()
    {
        await SeedAsync();
        var traces = new TurnTraceRepository(_db);
        var trace = new TurnTraceRecord { SessionId = Original, UserMessageId = "u4", AssistantMessageId = "a5", StartedAtUtc = DateTime.UtcNow };
        await traces.SaveAsync(trace, []);

        var fork = (await _repo.GetSessionAsync((await _forker.ForkAsync(Original, "u6")).Session!.Id))!;

        Assert.Empty(await traces.GetBySessionAsync(fork.Id));
        foreach (var message in fork.Messages) Assert.Null(await traces.GetByMessageAsync(message.Id));
        Assert.Equal(trace.Id, Assert.Single(await traces.GetBySessionAsync(Original)).Id);

        // Deleting the fork leaves the original's traces alone.
        await _repo.DeleteSessionAsync(fork.Id);
        Assert.Single(await traces.GetBySessionAsync(Original));
    }

    [Fact]
    public async Task Fork_UnknownSessionOrNonUserMessage_IsRefused_AndStoresNothing()
    {
        await SeedAsync();
        var countBefore = (await _repo.GetSessionsAsync()).Count;

        Assert.Equal(ChatForkStatus.SessionNotFound, (await _forker.ForkAsync("missing", "u4")).Status);
        Assert.Equal(ChatForkStatus.MessageNotFound, (await _forker.ForkAsync(Original, "a5")).Status);
        Assert.Equal(ChatForkStatus.MessageNotFound, (await _forker.ForkAsync(Original, "S")).Status);
        Assert.Equal(ChatForkStatus.MessageNotFound, (await _forker.ForkAsync(Original, "nope")).Status);
        Assert.Equal(countBefore, (await _repo.GetSessionsAsync()).Count);
    }

    [Fact]
    public async Task Fork_AtTheFirstMessage_IsAnEmptySessionWithThatPrompt()
    {
        await SeedAsync();

        var result = await _forker.ForkAsync(Original, "u0");

        Assert.Equal("text of u0", result.Prompt);
        Assert.Empty((await _repo.GetSessionAsync(result.Session!.Id))!.Messages);
    }
}
