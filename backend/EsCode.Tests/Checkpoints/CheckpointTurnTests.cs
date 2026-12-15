using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Checkpoints;

namespace EsCode.Tests.Checkpoints;

/// <summary>A real agent turn (scripted model, real tools) followed by a rewind to the message that started it.</summary>
public sealed class CheckpointTurnTests : IDisposable
{
    private readonly CheckpointTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static string WriteCall(string path, string content) =>
        $"{{\"path\":\"{path}\",\"content\":\"{content}\"}}";

    /// <summary>An existing file is changed with edit_file (write_file only creates new files, issue #52).</summary>
    private static string EditCall(string path, string from, string to) =>
        $"{{\"path\":\"{path}\",\"target\":\"{from}\",\"replacement\":\"{to}\"}}";

    [Fact]
    public async Task AgentChangesThreeFilesCreatesOne_AndATerminalCommandCreatesAnother_RewindUndoesAllOfIt()
    {
        var settingsService = _host.Get<ISettingsService>();
        var settings = await settingsService.GetSettingsAsync();
        settings.TerminalApprovalPolicy = "auto_all";
        await settingsService.SaveSettingsAsync(settings);

        _host.Write("src/one.txt", "one v1");
        _host.Write("src/two.txt", "two v1");
        _host.Write("src/three.txt", "three v1");
        _host.Write(".gitignore", "*.cache\n");
        _host.Write("local.cache", "ignored, the user's own");
        var before = CheckpointTestHost.HashTree(_host.Workspace);

        _host.Llm.EnqueueToolCalls(
            ("edit_file", EditCall("src/one.txt", "one v1", "one by agent")),
            ("edit_file", EditCall("src/two.txt", "two v1", "two by agent")),
            ("edit_file", EditCall("src/three.txt", "three v1", "three by agent")),
            ("write_file", WriteCall("src/four.txt", "created by agent")));
        // Runs unchanged in PowerShell and /bin/sh; the redirect makes the shell create a file no diff record knows.
        _host.Llm.EnqueueToolCalls(("run_terminal", "{\"command\":\"echo generated > made-by-command.txt\"}"));
        _host.Llm.EnqueueText("Changed three files, created one and ran the generator command for you.");

        // Not provably safe (a redirection), so it is asked even under auto_all (issue #52): the test user approves.
        var approvals = _host.Get<ITerminalApprovalService>();
        using var listener = approvals.RegisterSessionListener("turn", request => approvals.ResolveApproval(request.ApprovalId, TerminalApprovalDecision.ApproveOnce));
        var events = await _host.RunTurnAsync("turn", "update the files");

        Assert.Equal("done", events[^1].Type);
        Assert.Equal("one by agent", _host.Read("src/one.txt"));
        Assert.True(_host.Exists("src/four.txt"));
        Assert.True(_host.Exists("made-by-command.txt"), "the terminal command should have created its file");

        // The checkpoint event names the user message it belongs to, before any tool ran.
        var checkpointEvent = Assert.Single(events, e => e.Type == "checkpoint");
        Assert.True(events.IndexOf(checkpointEvent) < events.FindIndex(e => e.Type == "tool_start"));
        var session = (await _host.Get<IChatRepository>().GetSessionAsync("turn"))!;
        var userMessage = session.Messages.Single(m => m.Role == "user");
        Assert.Equal(userMessage.Id, checkpointEvent.MessageId);
        Assert.Equal(userMessage.Id, checkpointEvent.Checkpoint!.MessageId);

        var result = await _host.Checkpoints.RestoreAsync("turn", checkpointEvent.Checkpoint.Id, restoreChat: true);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        // ".ai" is the app's own folder: it is created while the turn is prepared, before the snapshot, and stays.
        var after = CheckpointTestHost.HashTree(_host.Workspace);
        foreach (var key in after.Keys.Where(k => k.StartsWith(".ai/", StringComparison.Ordinal)).ToList()) after.Remove(key);
        Assert.Equal(before, after);
        Assert.Equal(
            ["made-by-command.txt:delete", "src/four.txt:delete", "src/one.txt:modify", "src/three.txt:modify", "src/two.txt:modify"],
            result.Roots!.Single().Files.Select(f => $"{f.Path}:{f.Change}"));
        Assert.Equal("update the files", result.RestoredPrompt);
        Assert.Empty((await _host.Get<IChatRepository>().GetSessionAsync("turn"))!.Messages);
        Assert.Equal(4, result.CancelledDiffIds!.Count);
        Assert.Equal("ignored, the user's own", _host.Read("local.cache"));
    }

    [Fact]
    public async Task EveryUserMessageGetsItsOwnCheckpoint_AndAnEarlierOneRewindsSeveralTurns()
    {
        _host.Write("a.txt", "v0");
        _host.Llm.EnqueueToolCalls(("edit_file", EditCall("a.txt", "v0", "v1")));
        _host.Llm.EnqueueText("First change is done, the file now holds the first version.");
        var first = await _host.RunTurnAsync("multi", "first");
        _host.Llm.EnqueueToolCalls(("edit_file", EditCall("a.txt", "v1", "v2")));
        _host.Llm.EnqueueText("Second change is done, the file now holds the second version.");
        var second = await _host.RunTurnAsync("multi", "second");

        var checkpoints = (await _host.Checkpoints.ListAsync("multi"))!.Checkpoints;
        Assert.Equal(2, checkpoints.Count);
        var userMessages = (await _host.Get<IChatRepository>().GetSessionAsync("multi"))!.Messages.Where(m => m.Role == "user").ToList();
        Assert.Equal(userMessages.Select(m => m.Id), checkpoints.Select(c => c.MessageId));
        Assert.Equal("v2", _host.Read("a.txt"));

        // Back to before the second message: the first turn's work stays.
        var toSecond = await _host.Checkpoints.RestoreAsync("multi", second.Single(e => e.Type == "checkpoint").Checkpoint!.Id, false);
        Assert.Equal(CheckpointOutcome.Ok, toSecond.Status);
        Assert.Equal("v1", _host.Read("a.txt"));

        // Back to before the first message.
        var toFirst = await _host.Checkpoints.RestoreAsync("multi", first.Single(e => e.Type == "checkpoint").Checkpoint!.Id, false);
        Assert.Equal(CheckpointOutcome.Ok, toFirst.Status);
        Assert.Equal("v0", _host.Read("a.txt"));
    }

    [Fact]
    public async Task WithoutGit_TheTurnStillRuns_WithOneNoticeAndNoCheckpoint()
    {
        using var host = new CheckpointTestHost(gitExecutable: "escode-test-git-that-does-not-exist");
        host.Write("a.txt", "v0");
        host.Llm.EnqueueToolCalls(("edit_file", EditCall("a.txt", "v0", "v1")));
        host.Llm.EnqueueText("The change is done and the file now holds the new version.");

        var events = await host.RunTurnAsync("nogit", "change it");

        Assert.Equal("done", events[^1].Type);
        Assert.Equal("v1", host.Read("a.txt"));
        Assert.DoesNotContain(events, e => e.Type is "checkpoint" or "error");
        var notice = Assert.Single(events, e => e.Type == "notice");
        Assert.Contains("Git", notice.Text);
        Assert.False(Directory.Exists(Path.Combine(host.CheckpointDirectory, "git-support", "none")));
    }

    [Fact]
    public async Task StoppedBeforeTheSnapshot_TheTurnEndsCancelled_WithoutAnException()
    {
        _host.Write("a.txt", "v0");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var result = await _host.Checkpoints.CaptureForTurnAsync("s-cancel", "m1", Workspace.SingleRoot(_host.Workspace), cts.Token);

        Assert.Null(result.Checkpoint);
        Assert.Null(result.Notice);
    }

    [Fact]
    public async Task SnapshotFailure_DoesNotFailTheTurn()
    {
        // A store root that cannot be created (a file is in the way) makes every Git call fail.
        var blocked = Path.Combine(_host.TempDir, "blocked-store");
        File.WriteAllText(blocked, "not a directory");
        var options = new CheckpointStoreOptions { RootDirectory = Path.Combine(blocked, "store") };
        var runner = new ShadowGitRunner(options);
        var factory = new ShadowRepositoryFactory(runner, options);
        var store = _host.Get<CheckpointRepository>();
        var cleaner = new CheckpointCleaner(factory, store);
        var service = new CheckpointService(
            options, runner, factory, store,
            new CheckpointRestorer(options, runner, factory, store, _host.Get<IChatRepository>(), _host.Get<IWorkspaceRepository>(),
                _host.Get<IPendingDiffCanceller>(), _host.Get<ISessionTurnTracker>(), _host.Get<IAuditRepository>(), cleaner),
            _host.Get<IChatRepository>(), _host.Get<IAuditRepository>(), cleaner);
        await _host.CreateSessionAsync("s1");
        _host.Write("a.txt", "x");

        var result = await service.CaptureForTurnAsync("s1", "m1", Workspace.SingleRoot(_host.Workspace));

        Assert.Null(result.Checkpoint);
        Assert.False(string.IsNullOrWhiteSpace(result.Notice));
    }
}
