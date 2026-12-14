using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Checkpoints;

/// <summary>Snapshot → change the workspace → restore, in temp folders, through the real shadow repositories.</summary>
public sealed class CheckpointRestoreTests : IDisposable
{
    private readonly CheckpointTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Restore_PutsModifiedAddedAndDeletedFilesBack_ByteForByte()
    {
        await _host.CreateSessionAsync("s1");
        // A project that asks Git for line-ending conversion must still get its bytes back unchanged.
        _host.Write(".gitattributes", "* text eol=crlf\n");
        _host.Write("src/a.cs", "class A { }\n");
        _host.Write("src/b.cs", "class B { }\r\nwith crlf\r\n");
        _host.Write("docs/readme.md", "# Title\n\nmixed\r\nendings\n");
        _host.WriteBytes("assets/logo.bin", [0, 1, 2, 255, 13, 10, 0, 254]);
        _host.Write("to-delete.txt", "the agent will delete me\n");
        var before = CheckpointTestHost.HashTree(_host.Workspace);

        var checkpoint = await _host.CaptureAsync("s1");

        // The "agent": changes three files, creates one, deletes one.
        _host.Write("src/a.cs", "class A { int changed; }\n");
        _host.Write("src/b.cs", "rewritten\n");
        _host.WriteBytes("assets/logo.bin", [9, 9, 9]);
        _host.Write("src/new-file.cs", "class New { }\n");
        _host.Delete("to-delete.txt");

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.False(_host.Exists("src/new-file.cs"));
        Assert.Equal(before, CheckpointTestHost.HashTree(_host.Workspace));
        var files = Assert.Single(result.Roots!).Files;
        Assert.Equal(
            ["assets/logo.bin:modify", "src/a.cs:modify", "src/b.cs:modify", "src/new-file.cs:delete", "to-delete.txt:recreate"],
            files.Select(f => $"{f.Path}:{f.Change}"));
    }

    [Fact]
    public async Task Restore_RemovesFilesAProcessCreated_AndTheFoldersThatBecomeEmpty()
    {
        await _host.CreateSessionAsync("s1");
        _host.Write("package.json", "{}\n");
        var before = CheckpointTestHost.HashTree(_host.Workspace);
        var checkpoint = await _host.CaptureAsync("s1");

        // What a terminal command (a scaffolder, a code generator) leaves behind: files no diff record knows about.
        _host.Write("generated/client/api.ts", "export {};\n");
        _host.Write("generated/client/models/user.ts", "export {};\n");
        _host.Write("build-output.txt", "done\n");

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.False(Directory.Exists(Path.Combine(_host.Workspace, "generated")));
        Assert.Equal(before, CheckpointTestHost.HashTree(_host.Workspace));
    }

    [Fact]
    public async Task RestoreCanBeUndone_ByRestoringThePreRestoreCheckpoint()
    {
        await _host.CreateSessionAsync("s1");
        _host.Write("a.txt", "original\n");
        _host.Write("gone-later.txt", "original\n");
        var checkpoint = await _host.CaptureAsync("s1");

        _host.Write("a.txt", "agent version\n");
        _host.Write("created.txt", "agent file\n");
        _host.Delete("gone-later.txt");
        var afterAgent = CheckpointTestHost.HashTree(_host.Workspace);

        var restore = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);
        Assert.Equal("original\n", _host.Read("a.txt"));
        Assert.NotNull(restore.UndoCheckpointId);

        var listed = (await _host.Checkpoints.ListAsync("s1"))!.Checkpoints;
        var undoRecord = Assert.Single(listed, c => c.Kind == Checkpoint.PreRestoreKind);
        Assert.Equal(restore.UndoCheckpointId, undoRecord.Id);

        var undo = await _host.Checkpoints.RestoreAsync("s1", restore.UndoCheckpointId!, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, undo.Status);
        Assert.Equal(afterAgent, CheckpointTestHost.HashTree(_host.Workspace));
    }

    [Fact]
    public async Task Preview_ListsExactlyTheFilesTheRestoreThenChanges()
    {
        await _host.CreateSessionAsync("s1");
        _host.Write("keep.txt", "untouched\n");
        _host.Write("edit.txt", "v1\n");
        _host.Write("dir/remove-me.txt", "v1\n");
        var checkpoint = await _host.CaptureAsync("s1");

        _host.Write("edit.txt", "v2\n");
        _host.Delete("dir/remove-me.txt");
        _host.Write("added/one.txt", "new\n");
        _host.Write("added/two.txt", "new\n");
        var beforeRestore = CheckpointTestHost.HashTree(_host.Workspace);

        var preview = await _host.Checkpoints.PreviewAsync("s1", checkpoint.Id);
        Assert.Equal(CheckpointOutcome.Ok, preview.Status);
        // A preview changes nothing.
        Assert.Equal(beforeRestore, CheckpointTestHost.HashTree(_host.Workspace));

        var restore = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);
        var afterRestore = CheckpointTestHost.HashTree(_host.Workspace);

        var previewed = preview.Preview!.Roots.Single().Files;
        Assert.Equal(previewed, restore.Roots!.Single().Files);

        // And against the disk itself: the files whose presence or bytes differ are exactly the previewed ones.
        var changedOnDisk = beforeRestore.Keys.Union(afterRestore.Keys)
            .Where(k => !k.EndsWith('/'))
            .Where(k => beforeRestore.GetValueOrDefault(k) != afterRestore.GetValueOrDefault(k))
            .OrderBy(k => k, StringComparer.Ordinal);
        Assert.Equal(previewed.Select(f => f.Path), changedOnDisk);
        Assert.Equal(
            ["added/one.txt:delete", "added/two.txt:delete", "dir/remove-me.txt:recreate", "edit.txt:modify"],
            previewed.Select(f => $"{f.Path}:{f.Change}"));
    }

    [Fact]
    public async Task Restore_WithNothingChanged_TouchesNothing_AndCreatesNoUndoCheckpoint()
    {
        await _host.CreateSessionAsync("s1");
        _host.Write("a.txt", "same\n");
        var checkpoint = await _host.CaptureAsync("s1");

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Empty(result.Roots!.Single().Files);
        Assert.Null(result.UndoCheckpointId);
    }

    [Fact]
    public async Task MultiRootWorkspace_IsOneCheckpoint_AndEveryRootIsRestoredTogether()
    {
        var api = _host.NewRoot("api");
        var mobile = _host.NewRoot("mobile");
        var (_, workspace) = await _host.CreateWorkspaceSessionAsync("multi", api, mobile);
        _host.Write("server.cs", "v1\n", api);
        _host.Write("app.ts", "v1\n", mobile);
        var beforeApi = CheckpointTestHost.HashTree(api);
        var beforeMobile = CheckpointTestHost.HashTree(mobile);

        var checkpoint = await _host.CaptureAsync("multi", workspace);
        Assert.Equal(2, checkpoint.Roots.Count);
        Assert.Equal(2, checkpoint.FileCount);
        Assert.NotEqual(_host.ShadowGitDir(api), _host.ShadowGitDir(mobile));

        _host.Write("server.cs", "v2\n", api);
        _host.Write("extra.cs", "new\n", api);
        _host.Write("app.ts", "v2\n", mobile);

        var preview = await _host.Checkpoints.PreviewAsync("multi", checkpoint.Id);
        Assert.Equal(2, preview.Preview!.Roots.Count);

        var result = await _host.Checkpoints.RestoreAsync("multi", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal(beforeApi, CheckpointTestHost.HashTree(api));
        Assert.Equal(beforeMobile, CheckpointTestHost.HashTree(mobile));
        Assert.Equal(["extra.cs", "server.cs"], result.Roots!.Single(r => r.RootName == "api").Files.Select(f => f.Path));
        Assert.Equal(["app.ts"], result.Roots!.Single(r => r.RootName == "mobile").Files.Select(f => f.Path));
    }

    [Fact]
    public async Task ARootThatCannotBeSnapshotted_MeansNoCheckpointAtAll_WithANotice()
    {
        var good = _host.NewRoot("good");
        _host.Write("a.txt", "x\n", good);
        var workspace = new Workspace { Name = "broken" };
        workspace.AddRoot(good);
        workspace.AddRoot(Path.Combine(_host.TempDir, "does-not-exist"));
        await _host.CreateSessionAsync("s-broken", good);

        var result = await _host.Checkpoints.CaptureForTurnAsync("s-broken", "m1", workspace);

        Assert.Null(result.Checkpoint);
        Assert.False(string.IsNullOrWhiteSpace(result.Notice));
        Assert.Empty((await _host.Checkpoints.ListAsync("s-broken"))!.Checkpoints);
    }
}
