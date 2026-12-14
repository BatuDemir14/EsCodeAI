using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Checkpoints;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Checkpoints;

/// <summary>"Files + chat" restore: message deletion, pending diffs and the interaction with chat summaries.</summary>
public sealed class CheckpointChatRestoreTests : IDisposable
{
    private readonly CheckpointTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task FilesAndChat_DeletesTheMessageAndEverythingAfterIt_AndCancelsLaterPendingDiffs()
    {
        await _host.CreateSessionAsync("s1");
        var diffs = _host.Get<IDiffReviewService>();
        _host.Write("a.txt", "v1\n");
        _host.Write("b.txt", "v1\n");

        var u1 = await _host.AddMessageAsync("s1", "user", "first request");
        await _host.AddMessageAsync("s1", "assistant", "first answer");
        // A diff from before the checkpoint stays pending.
        var early = await diffs.ProposeFileChangeAsync(_host.Workspace, "a.txt", "v2\n", applyToDiskWithCheckpoint: true, "s1");
        await Task.Delay(5);

        var u2 = new ChatMessage { SessionId = "s1", Role = "user", Content = "second request" };
        var checkpoint = await _host.CaptureAsync("s1", messageId: u2.Id);
        await Task.Delay(5);
        await _host.Get<IChatRepository>().AppendMessageAsync(u2);
        var late = await diffs.ProposeFileChangeAsync(_host.Workspace, "b.txt", "agent\n", applyToDiskWithCheckpoint: true, "s1");
        var created = await diffs.ProposeFileChangeAsync(_host.Workspace, "c.txt", "agent\n", applyToDiskWithCheckpoint: true, "s1");
        await _host.AddMessageAsync("s1", "assistant", "second answer");
        await _host.AddMessageAsync("s1", "user", "third request");
        await _host.AddMessageAsync("s1", "assistant", "third answer");

        var preview = await _host.Checkpoints.PreviewAsync("s1", checkpoint.Id);
        Assert.Equal(4, preview.Preview!.MessagesToDelete);
        Assert.Equal(2, preview.Preview.PendingDiffsToCancel);
        Assert.True(preview.Preview.ChatRestoreAvailable);

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: true);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal("second request", result.RestoredPrompt);
        Assert.Equal(4, result.DeletedMessageIds!.Count);
        var session = (await _host.Get<IChatRepository>().GetSessionAsync("s1"))!;
        Assert.Equal(["first request", "first answer"], session.Messages.Select(m => m.Content));
        Assert.Equal(u1.Id, session.Messages[0].Id);

        // Files: back to the checkpoint (which already had the early diff applied).
        Assert.Equal("v2\n", _host.Read("a.txt"));
        Assert.Equal("v1\n", _host.Read("b.txt"));
        Assert.False(_host.Exists("c.txt"));

        // Diffs: the two created after the checkpoint are closed, the earlier one is still reviewable.
        Assert.Equal(new[] { late.Id, created.Id }.Order(), result.CancelledDiffIds!.Order());
        var pending = await diffs.GetDiffsAsync(_host.Workspace, DiffReviewStatus.Pending);
        Assert.Equal([early.Id], pending.Select(d => d.Id));
        var rejected = await diffs.GetDiffsAsync(_host.Workspace, DiffReviewStatus.Rejected);
        Assert.Equal(2, rejected.Count);

        // The checkpoint of the deleted message is gone with it; only the undo checkpoint remains.
        var remaining = (await _host.Checkpoints.ListAsync("s1"))!.Checkpoints;
        Assert.Equal([Checkpoint.PreRestoreKind], remaining.Select(c => c.Kind));
    }

    [Fact]
    public async Task FilesOnly_KeepsEveryMessage_ButStillCancelsLaterPendingDiffs()
    {
        await _host.CreateSessionAsync("s1");
        _host.Write("a.txt", "v1\n");
        var u1 = new ChatMessage { SessionId = "s1", Role = "user", Content = "request" };
        var checkpoint = await _host.CaptureAsync("s1", messageId: u1.Id);
        await Task.Delay(5);
        await _host.Get<IChatRepository>().AppendMessageAsync(u1);
        var diff = await _host.Get<IDiffReviewService>().ProposeFileChangeAsync(_host.Workspace, "a.txt", "agent\n", true, "s1");
        await _host.AddMessageAsync("s1", "assistant", "answer");

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Empty(result.DeletedMessageIds!);
        Assert.Null(result.RestoredPrompt);
        Assert.Equal(2, (await _host.Get<IChatRepository>().GetSessionAsync("s1"))!.Messages.Count);
        Assert.Equal([diff.Id], result.CancelledDiffIds);
        Assert.Equal("v1\n", _host.Read("a.txt"));
        // Rejecting the cancelled diff later must not rewrite the restored file.
        Assert.Empty(await _host.Get<IDiffReviewService>().GetDiffsAsync(_host.Workspace, DiffReviewStatus.Pending));
    }

    [Fact]
    public async Task RestorePointInsideASummarisedRange_DropsTheSummary_AndReactivatesTheMessagesItCovered()
    {
        await _host.CreateSessionAsync("s1");
        var chat = _host.Get<IChatRepository>();
        _host.Write("a.txt", "v1\n");

        var u1 = await _host.AddMessageAsync("s1", "user", "one");
        var a1 = await _host.AddMessageAsync("s1", "assistant", "answer one");
        var u2 = new ChatMessage { SessionId = "s1", Role = "user", Content = "two", CreatedAtUtc = DateTime.UtcNow };
        var checkpoint = await _host.CaptureAsync("s1", messageId: u2.Id);
        await Task.Delay(5);
        await chat.AppendMessageAsync(u2);
        var a2 = await _host.AddMessageAsync("s1", "assistant", "answer two");
        await _host.AddMessageAsync("s1", "user", "three");
        await _host.AddMessageAsync("s1", "assistant", "answer three");

        // Compaction summarised one..answer two; the summary sits right after "answer two" and talks about "two".
        var compacted = new[] { u1, a1, u2, a2 };
        foreach (var m in compacted) m.IsCompacted = true;
        var summary = new ChatMessage
        {
            SessionId = "s1",
            Role = ChatMessage.SummaryRole,
            Content = "Summary of one and two.",
            CreatedAtUtc = a2.CreatedAtUtc.AddTicks(1),
            CompactedMessageCount = 4
        };
        await chat.ApplyCompactionAsync(summary, compacted);
        _host.Write("a.txt", "agent\n");

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: true);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        var messages = (await chat.GetSessionAsync("s1"))!.Messages;
        // No summary is left describing deleted messages, and the two kept messages are live again.
        Assert.Equal(["one", "answer one"], messages.Select(m => m.Content));
        Assert.All(messages, m => Assert.False(m.IsCompacted));
        Assert.Contains(summary.Id, result.DeletedMessageIds!);
        Assert.Equal(new[] { u1.Id, a1.Id }.Order(), result.ReactivatedMessageIds!.Order());
    }

    [Fact]
    public void Planner_KeepsAnEarlierSummary_AndMakesItTheActiveOneAgain()
    {
        // S1 summarised m0..m1 and was itself absorbed by S2, which also covers m2..m5. Restore point: m4.
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        ChatMessage Msg(string id, string role, int minute, bool compacted) =>
            new() { Id = id, Role = role, Content = id, CreatedAtUtc = t.AddMinutes(minute), IsCompacted = compacted };

        var messages = new List<ChatMessage>
        {
            Msg("m0", "user", 0, true), Msg("m1", "assistant", 1, true),
            Msg("S1", ChatMessage.SummaryRole, 2, true),
            Msg("m2", "user", 3, true), Msg("m3", "assistant", 4, true),
            Msg("m4", "user", 5, true), Msg("m5", "assistant", 6, true),
            Msg("S2", ChatMessage.SummaryRole, 7, false),
            Msg("m6", "user", 8, false), Msg("m7", "assistant", 9, false)
        };

        var plan = ChatRewindPlanner.Plan(messages, "m4", t.AddMinutes(5));

        Assert.Equal(["m4", "m5", "S2", "m6", "m7"], plan.Deleted.Select(m => m.Id));
        // S1 accurately describes m0..m1, so those stay compacted; m2..m3 lost their summary.
        Assert.Equal(["S1", "m2", "m3"], plan.Reactivated.Select(m => m.Id));
        Assert.Equal("m4", plan.RestoredPrompt);
    }

    [Fact]
    public void Planner_LeavesCompactionAlone_WhenTheRestorePointIsAfterTheSummary()
    {
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var messages = new List<ChatMessage>
        {
            new() { Id = "m0", Role = "user", CreatedAtUtc = t, IsCompacted = true },
            new() { Id = "m1", Role = "assistant", CreatedAtUtc = t.AddMinutes(1), IsCompacted = true },
            new() { Id = "S", Role = ChatMessage.SummaryRole, CreatedAtUtc = t.AddMinutes(2) },
            new() { Id = "m2", Role = "user", Content = "retry me", CreatedAtUtc = t.AddMinutes(3) },
            new() { Id = "m3", Role = "assistant", CreatedAtUtc = t.AddMinutes(4) }
        };

        var plan = ChatRewindPlanner.Plan(messages, "m2", t.AddMinutes(3));

        Assert.Equal(["m2", "m3"], plan.Deleted.Select(m => m.Id));
        Assert.Empty(plan.Reactivated);
        Assert.Equal("retry me", plan.RestoredPrompt);
    }

    [Fact]
    public void Planner_FallsBackToTheCheckpointTime_WhenTheUserMessageWasNeverStored()
    {
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var messages = new List<ChatMessage>
        {
            new() { Id = "m0", Role = "user", CreatedAtUtc = t },
            new() { Id = "m1", Role = "assistant", CreatedAtUtc = t.AddMinutes(1) },
            new() { Id = "m2", Role = "user", CreatedAtUtc = t.AddMinutes(10) },
            new() { Id = "m3", Role = "assistant", CreatedAtUtc = t.AddMinutes(11) }
        };

        var later = ChatRewindPlanner.Plan(messages, "never-stored", t.AddMinutes(5));
        var nothingAfter = ChatRewindPlanner.Plan(messages, "never-stored", t.AddMinutes(30));

        Assert.Equal(["m2", "m3"], later.Deleted.Select(m => m.Id));
        Assert.Null(later.RestoredPrompt);
        Assert.Empty(nothingAfter.Deleted);
    }

    [Fact]
    public async Task PreRestoreCheckpoint_RestoresFilesOnly_EvenWhenChatIsRequested()
    {
        await _host.CreateSessionAsync("s1");
        _host.Write("a.txt", "v1\n");
        var u1 = await _host.AddMessageAsync("s1", "user", "request");
        var checkpoint = await _host.CaptureAsync("s1", messageId: u1.Id);
        await _host.AddMessageAsync("s1", "assistant", "answer");
        _host.Write("a.txt", "agent\n");
        var restore = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        var preview = await _host.Checkpoints.PreviewAsync("s1", restore.UndoCheckpointId!);
        var undo = await _host.Checkpoints.RestoreAsync("s1", restore.UndoCheckpointId!, restoreChat: true);

        Assert.False(preview.Preview!.ChatRestoreAvailable);
        Assert.Equal(0, preview.Preview.MessagesToDelete);
        Assert.Equal(CheckpointOutcome.Ok, undo.Status);
        Assert.Empty(undo.DeletedMessageIds!);
        Assert.Equal("agent\n", _host.Read("a.txt"));
        Assert.Equal(2, (await _host.Get<IChatRepository>().GetSessionAsync("s1"))!.Messages.Count);
    }
}
