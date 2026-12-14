using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Checkpoints;

/// <summary>
/// A restore and an agent turn never run on the same session or folder at once. One side is held inside its
/// critical window with a gate (no sleeps) while the other is attempted.
/// </summary>
public sealed class CheckpointConcurrencyTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>A restore that stops right before it touches its second file, until released.</summary>
    private sealed class HeldRestore : IDisposable
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _release = new(false);
        private int _calls;

        public CheckpointTestHost Host { get; }
        public Checkpoint Checkpoint { get; private set; } = null!;
        public Task<CheckpointRestoreResult> Restore { get; private set; } = null!;

        public HeldRestore()
        {
            Host = new CheckpointTestHost(beforeApplyFile: _ =>
            {
                if (Interlocked.Increment(ref _calls) != 2) return;
                _entered.TrySetResult();
                Assert.True(_release.Wait(Patience), "The held restore was never released.");
            });
        }

        public async Task StartAsync()
        {
            await Host.CreateSessionAsync("s1");
            foreach (var name in new[] { "a", "b", "c", "d" }) Host.Write($"{name}.txt", "v1\n");
            Checkpoint = await Host.CaptureAsync("s1");
            foreach (var name in new[] { "a", "b", "c", "d" }) Host.Write($"{name}.txt", "v2\n");

            Restore = Task.Run(() => Host.Checkpoints.RestoreAsync("s1", Checkpoint.Id, restoreChat: false));
            await _entered.Task.WaitAsync(Patience);
        }

        public async Task<CheckpointRestoreResult> ReleaseAsync()
        {
            _release.Set();
            return await Restore.WaitAsync(Patience);
        }

        public void Dispose()
        {
            _release.Set();
            Host.Dispose();
            _release.Dispose();
        }
    }

    [Fact]
    public async Task WhileARestoreRuns_ASecondRestoreOnTheSameFolders_IsRefused()
    {
        using var held = new HeldRestore();
        await held.StartAsync();
        // Another session on the same folder has its own checkpoint; the files are shared, so it must wait too.
        await held.Host.CreateSessionAsync("other");
        var otherCheckpoint = new Checkpoint
        {
            SessionId = "other",
            MessageId = "m",
            CommitHash = held.Checkpoint.CommitHash,
            Roots = held.Checkpoint.Roots
        };
        held.Host.Get<EsCode.Infrastructure.Checkpoints.CheckpointRepository>().Insert(otherCheckpoint);

        var sameSession = await held.Host.Checkpoints.RestoreAsync("s1", held.Checkpoint.Id, restoreChat: false);
        var otherSession = await held.Host.Checkpoints.RestoreAsync("other", otherCheckpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Busy, sameSession.Status);
        Assert.Equal(CheckpointOutcome.Busy, otherSession.Status);

        var first = await held.ReleaseAsync();
        Assert.Equal(CheckpointOutcome.Ok, first.Status);
        Assert.All(new[] { "a", "b", "c", "d" }, name => Assert.Equal("v1\n", held.Host.Read($"{name}.txt")));

        // Once it is over the folder is free again.
        var later = await held.Host.Checkpoints.RestoreAsync("other", otherCheckpoint.Id, restoreChat: false);
        Assert.Equal(CheckpointOutcome.Ok, later.Status);
    }

    [Theory]
    [InlineData("s1")]
    [InlineData("a-different-session")]
    public async Task WhileARestoreRuns_ATurnOnTheSameFolder_IsRefusedBeforeItDoesAnything(string turnSessionId)
    {
        using var held = new HeldRestore();
        await held.StartAsync();
        held.Host.Llm.EnqueueToolCalls(("edit_file", "{\"path\":\"a.txt\",\"target\":\"v1\",\"replacement\":\"from the turn\"}"));
        held.Host.Llm.EnqueueText("done");

        var events = await held.Host.RunTurnAsync(turnSessionId, "change a.txt");

        var error = Assert.Single(events);
        Assert.Equal("error", error.Type);
        Assert.Equal(AgentOrchestrator.RestoreInProgressMessage, error.Text);
        // No model call, no tool run, no job, no message, no snapshot of the half-restored folder.
        Assert.Empty(held.Host.Llm.Requests);
        Assert.DoesNotContain(held.Host.Get<IMultiAgentManager>().GetJobs(), j => j.SessionId == turnSessionId);
        Assert.Empty((await held.Host.Get<IChatRepository>().GetSessionAsync(turnSessionId))!.Messages);
        Assert.DoesNotContain(
            (await held.Host.Checkpoints.ListAsync(turnSessionId))!.Checkpoints,
            c => c.Kind == Checkpoint.TurnKind && c.Id != held.Checkpoint.Id);

        Assert.Equal(CheckpointOutcome.Ok, (await held.ReleaseAsync()).Status);
        Assert.Equal("v1\n", held.Host.Read("a.txt"));

        // After the restore the same message goes through.
        var retry = await held.Host.RunTurnAsync(turnSessionId, "change a.txt");
        Assert.Contains(retry, e => e.Type == "checkpoint");
        Assert.Equal("done", retry[^1].Type);
        Assert.Equal("from the turn\n", held.Host.Read("a.txt"));
    }

    [Fact]
    public async Task SnapshotRacingARestore_WaitsForIt_AndNeverRecordsAHalfRestoredFolder()
    {
        using var held = new HeldRestore();
        await held.StartAsync();
        // The restore is between its first and second file: the folder is half v1, half v2 right now.
        Assert.Equal(["v1\n", "v2\n"], new[] { "a", "b", "c", "d" }.Select(n => held.Host.Read($"{n}.txt")).Distinct().Order());

        var racing = Task.Run(() => held.Host.Checkpoints.CaptureForTurnAsync(
            "s1", "racing-message", Workspace.SingleRoot(held.Host.Workspace)));
        Assert.Equal(CheckpointOutcome.Ok, (await held.ReleaseAsync()).Status);
        var capture = await racing.WaitAsync(Patience);

        Assert.NotNull(capture.Checkpoint);
        // Same tree as the checkpoint that was restored: the snapshot was taken after the restore finished.
        Assert.Equal(
            held.Host.ShadowGit(null, "rev-parse", held.Checkpoint.CommitHash + "^{tree}"),
            held.Host.ShadowGit(null, "rev-parse", capture.Checkpoint!.CommitHash + "^{tree}"));
    }

    [Fact]
    public async Task WhileATurnRuns_ARestoreIsRefused_FromItsOwnSessionAndFromAnotherSessionOnTheSameFolder()
    {
        var gate = new GatedLlm();
        using var host = new CheckpointTestHost(wrapLlm: inner => gate.Wrap(inner));
        await host.CreateSessionAsync("s1");
        await host.CreateSessionAsync("other");
        host.Write("a.txt", "v1\n");
        var own = await host.CaptureAsync("s1");
        var foreign = await host.CaptureAsync("other");
        host.Write("a.txt", "v2\n");
        host.Llm.EnqueueText("A long enough final answer so that no extra summary call is needed here.");

        // The turn is inside its model call: it owns the session and the folder.
        var turn = Task.Run(() => host.RunTurnAsync("s1", "just answer"));
        await gate.Entered.WaitAsync(Patience);

        var ownRestore = await host.Checkpoints.RestoreAsync("s1", own.Id, restoreChat: false);
        var foreignRestore = await host.Checkpoints.RestoreAsync("other", foreign.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Busy, ownRestore.Status);
        Assert.Equal(CheckpointOutcome.Busy, foreignRestore.Status);
        Assert.Equal("v2\n", host.Read("a.txt"));

        gate.Release();
        var events = await turn.WaitAsync(Patience);
        Assert.Equal("done", events[^1].Type);

        Assert.Equal(CheckpointOutcome.Ok, (await host.Checkpoints.RestoreAsync("other", foreign.Id, restoreChat: false)).Status);
        Assert.Equal("v1\n", host.Read("a.txt"));
    }

    [Fact]
    public void Registry_ChecksAndRegistersInOneStep()
    {
        var tracker = new SessionTurnTracker();
        var root = Path.Combine(Path.GetTempPath(), "escode-registry-" + Guid.NewGuid().ToString("N"));
        var otherRoot = root + "-other";

        // Many restores race for one folder: exactly one wins.
        var claims = new IDisposable?[64];
        Parallel.For(0, claims.Length, i => claims[i] = tracker.TryBeginRestore("session-" + i, [root]));
        var winner = Assert.Single(claims, c => c is not null);

        Assert.Null(tracker.TryBeginTurn("some-turn", [root]));
        Assert.Null(tracker.TryBeginTurn("some-turn", [root + Path.DirectorySeparatorChar]));
        // An unrelated session on an unrelated folder is not affected.
        using (var unrelated = tracker.TryBeginRestore("unrelated", [otherRoot]))
        {
            Assert.NotNull(unrelated);
        }

        winner!.Dispose();

        // Turns share a folder with each other, but a restore is refused while any of them runs.
        using var turnA = tracker.TryBeginTurn("turn-a", [root]);
        using var turnB = tracker.TryBeginTurn("turn-b", [root]);
        Assert.NotNull(turnA);
        Assert.NotNull(turnB);
        Assert.Null(tracker.TryBeginRestore("restore", [root]));
        // Same session, different folder: still refused.
        Assert.Null(tracker.TryBeginRestore("turn-a", [otherRoot]));
        turnA!.Dispose();
        Assert.Null(tracker.TryBeginRestore("restore", [root]));
        turnB!.Dispose();
        using var free = tracker.TryBeginRestore("restore", [root]);
        Assert.NotNull(free);
    }

    [Fact]
    public void Registry_ComparesFoldersByRealPath()
    {
        if (OperatingSystem.IsWindows()) return; // creating symbolic links needs a privilege there
        var baseDir = Path.Combine(Path.GetTempPath(), "escode-registry-" + Guid.NewGuid().ToString("N"));
        var real = Path.Combine(baseDir, "real");
        var alias = Path.Combine(baseDir, "alias");
        Directory.CreateDirectory(real);
        Directory.CreateSymbolicLink(alias, real);
        try
        {
            var tracker = new SessionTurnTracker();
            using var restore = tracker.TryBeginRestore("a", [real]);
            Assert.NotNull(restore);
            Assert.Null(tracker.TryBeginTurn("b", [alias]));
        }
        finally
        {
            Directory.Delete(alias);
            Directory.Delete(baseDir, recursive: true);
        }
    }

    /// <summary>Holds the first model call open until released.</summary>
    private sealed class GatedLlm
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Entered => _entered.Task;
        public void Release() => _release.TrySetResult();
        public ILlmClient Wrap(ILlmClient inner) => new Client(this, inner);

        private sealed class Client(GatedLlm gate, ILlmClient inner) : ILlmClient
        {
            public LlmProviderKind SupportedKind => inner.SupportedKind;

            public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
                LlmCompletionRequest request,
                [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
            {
                gate._entered.TrySetResult();
                await gate._release.Task.WaitAsync(Patience, ct);
                await foreach (var chunk in inner.StreamChatAsync(request, ct))
                {
                    yield return chunk;
                }
            }

            public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
                inner.DiscoverModelsAsync(provider, apiKey, ct);

            public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(
                LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
                inner.TestConnectionAsync(provider, apiKey, modelId, ct);
        }
    }
}
