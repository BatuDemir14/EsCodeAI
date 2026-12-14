using EsCode.Application.Models;

namespace EsCode.Tests.Checkpoints;

/// <summary>A restore never writes or deletes through a symbolic link, and puts a snapshotted link back as a link.</summary>
public sealed class CheckpointSymlinkTests : IDisposable
{
    private readonly CheckpointTestHost _host = new();

    public void Dispose() => _host.Dispose();

    // Creating symbolic links needs a privilege on Windows that CI runners and most users do not have.
    private static bool CanLink => !OperatingSystem.IsWindows();

    [Fact]
    public async Task SnapshottedLink_IsRestoredAsALink_AndItsTargetOutsideTheRootIsNeverTouched()
    {
        if (!CanLink) return;
        await _host.CreateSessionAsync("s1");
        var outside = _host.NewRoot("outside");
        var outsideFile = Path.Combine(outside, "target.txt");
        File.WriteAllText(outsideFile, "outside content\n");
        _host.Write("keep.txt", "v1\n");
        File.CreateSymbolicLink(Path.Combine(_host.Workspace, "shortcut.txt"), outsideFile);

        var checkpoint = await _host.CaptureAsync("s1");
        // The link is stored as a link (its target path), not as a copy of the outside file.
        Assert.Contains("120000", _host.ShadowGit(null, "ls-tree", checkpoint.CommitHash, "shortcut.txt"));

        // The agent replaces the link with a regular file.
        File.Delete(Path.Combine(_host.Workspace, "shortcut.txt"));
        _host.Write("shortcut.txt", "now a regular file\n");

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal(outsideFile, new FileInfo(Path.Combine(_host.Workspace, "shortcut.txt")).LinkTarget);
        Assert.Equal("outside content\n", File.ReadAllText(outsideFile));
    }

    [Fact]
    public async Task FolderReplacedByALinkToOutside_IsRestoredWithoutWritingOrDeletingOutside()
    {
        if (!CanLink) return;
        await _host.CreateSessionAsync("s1");
        var outside = _host.NewRoot("outside");
        File.WriteAllText(Path.Combine(outside, "a.txt"), "outside a\n");
        File.WriteAllText(Path.Combine(outside, "only-outside.txt"), "outside only\n");
        _host.Write("src/a.txt", "inside a\n");
        _host.Write("src/b.txt", "inside b\n");
        var checkpoint = await _host.CaptureAsync("s1");

        // The folder becomes a link to a folder outside the workspace that has files with the same names.
        Directory.Delete(Path.Combine(_host.Workspace, "src"), recursive: true);
        Directory.CreateSymbolicLink(Path.Combine(_host.Workspace, "src"), outside);
        var outsideBefore = CheckpointTestHost.HashTree(outside);

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal(outsideBefore, CheckpointTestHost.HashTree(outside));
        Assert.Null(new DirectoryInfo(Path.Combine(_host.Workspace, "src")).LinkTarget);
        Assert.Equal("inside a\n", _host.Read("src/a.txt"));
        Assert.Equal("inside b\n", _host.Read("src/b.txt"));
    }

    [Fact]
    public async Task IgnoredLinkToOutside_InTheWayOfARestoredFile_IsNotFollowed()
    {
        if (!CanLink) return;
        await _host.CreateSessionAsync("s1");
        var outside = _host.NewRoot("outside");
        File.WriteAllText(Path.Combine(outside, "a.txt"), "outside a\n");
        _host.Write("gen/a.txt", "inside a\n");
        var checkpoint = await _host.CaptureAsync("s1");

        // "gen" becomes an *ignored* link, so the snapshot of "now" does not even see it; the checkpoint's
        // gen/a.txt would have to be written through the link.
        Directory.Delete(Path.Combine(_host.Workspace, "gen"), recursive: true);
        _host.Write(".gitignore", "gen\n");
        Directory.CreateSymbolicLink(Path.Combine(_host.Workspace, "gen"), outside);
        var outsideBefore = CheckpointTestHost.HashTree(outside);

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal(outsideBefore, CheckpointTestHost.HashTree(outside));
        var skipped = result.Roots!.Single().Skipped;
        Assert.Contains(skipped, s => s.Path == "gen/a.txt" && s.Reason == CheckpointSkippedFile.Blocked);
        Assert.NotNull(new DirectoryInfo(Path.Combine(_host.Workspace, "gen")).LinkTarget);
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("a/../../escape.txt")]
    [InlineData("/etc/passwd")]
    [InlineData(".git/config")]
    [InlineData("sub/.GIT/hooks/pre-commit")]
    [InlineData("")]
    [InlineData("a//b")]
    public void PathsThatCouldLeaveTheRootOrReachGitData_AreRejected(string path) =>
        Assert.False(EsCode.Infrastructure.Checkpoints.CheckpointPathRules.IsSafeRelativePath(path));

    [Theory]
    [InlineData(".env")]
    [InlineData("config/.env.production")]
    [InlineData("keys/id_rsa")]
    [InlineData("certs/site.PEM")]
    [InlineData("node_modules/x/index.js")]
    [InlineData("src/bin/tool")]
    [InlineData(".aws/credentials")]
    public void SecretsAndExcludedFolders_AreProtected(string path) =>
        Assert.True(EsCode.Infrastructure.Checkpoints.CheckpointPathRules.IsProtected(path));

    [Theory]
    [InlineData("src/app.cs")]
    [InlineData("environment.ts")]
    [InlineData("binary/readme.md")]
    [InlineData("bin")]
    public void OrdinaryFiles_AreNotProtected(string path) =>
        Assert.False(EsCode.Infrastructure.Checkpoints.CheckpointPathRules.IsProtected(path));
}
