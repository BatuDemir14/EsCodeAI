using EsCode.Application.Models;
using EsCode.Tests.Git;

namespace EsCode.Tests.Checkpoints;

/// <summary>What a snapshot or restore must never do: touch the project's own Git data, run project code, leak or delete excluded files.</summary>
public sealed class CheckpointSafetyTests : IDisposable
{
    private readonly CheckpointTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private void InitProjectRepository()
    {
        GitTestRepos.Git(_host.Workspace, "init");
        GitTestRepos.Git(_host.Workspace, "symbolic-ref", "HEAD", "refs/heads/feature/work");
        GitTestRepos.Git(_host.Workspace, "config", "user.email", "test@example.invalid");
        GitTestRepos.Git(_host.Workspace, "config", "user.name", "EsCode Test");
        GitTestRepos.Git(_host.Workspace, "config", "commit.gpgsign", "false");
        GitTestRepos.Git(_host.Workspace, "config", "core.autocrlf", "false");
    }

    [Fact]
    public async Task ProjectsOwnGitDirectory_IsByteIdentical_AfterSnapshotAndRestore()
    {
        await _host.CreateSessionAsync("s1");
        InitProjectRepository();
        _host.Write("tracked.txt", "committed\n");
        GitTestRepos.Git(_host.Workspace, "add", "-A");
        GitTestRepos.Git(_host.Workspace, "commit", "-m", "initial");
        _host.Write("staged.txt", "staged but not committed\n");
        GitTestRepos.Git(_host.Workspace, "add", "staged.txt");
        _host.Write("tracked.txt", "modified, unstaged\n");

        var gitDir = Path.Combine(_host.Workspace, ".git");
        var gitBefore = CheckpointTestHost.HashTree(gitDir);
        var head = GitTestRepos.Git(_host.Workspace, "rev-parse", "HEAD");
        var index = GitTestRepos.Git(_host.Workspace, "ls-files", "--stage");

        var checkpoint = await _host.CaptureAsync("s1");
        Assert.Equal(gitBefore, CheckpointTestHost.HashTree(gitDir));
        Assert.DoesNotContain(_host.SnapshotPaths(checkpoint.CommitHash), p => p.StartsWith(".git/", StringComparison.Ordinal));

        _host.Write("tracked.txt", "agent edit\n");
        _host.Write("agent-new.txt", "agent\n");
        _host.Delete("staged.txt");
        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal("modified, unstaged\n", _host.Read("tracked.txt"));
        Assert.Equal("staged but not committed\n", _host.Read("staged.txt"));
        // HEAD, index, refs, objects, config: every file under .git has the same bytes as before.
        Assert.Equal(gitBefore, CheckpointTestHost.HashTree(gitDir));
        Assert.Equal(head, GitTestRepos.Git(_host.Workspace, "rev-parse", "HEAD"));
        Assert.Equal("feature/work", GitTestRepos.Git(_host.Workspace, "symbolic-ref", "--short", "HEAD"));
        Assert.Equal(index, GitTestRepos.Git(_host.Workspace, "ls-files", "--stage"));
    }

    [Fact]
    public async Task NestedRepository_IsNeitherSnapshottedNorModified()
    {
        await _host.CreateSessionAsync("s1");
        _host.Write("top.txt", "v1\n");
        var nested = Path.Combine(_host.Workspace, "vendor", "lib");
        Directory.CreateDirectory(nested);
        GitTestRepos.Git(nested, "init");
        File.WriteAllText(Path.Combine(nested, "lib.txt"), "nested v1\n");
        // A nested repository with no commit at all must not break the snapshot either.
        var empty = Path.Combine(_host.Workspace, "fresh");
        Directory.CreateDirectory(empty);
        GitTestRepos.Git(empty, "init");
        File.WriteAllText(Path.Combine(empty, "draft.txt"), "draft v1\n");

        var checkpoint = await _host.CaptureAsync("s1");
        Assert.Equal(["top.txt"], _host.SnapshotPaths(checkpoint.CommitHash));

        _host.Write("top.txt", "v2\n");
        File.WriteAllText(Path.Combine(nested, "lib.txt"), "nested v2\n");
        File.WriteAllText(Path.Combine(empty, "draft.txt"), "draft v2\n");
        var nestedBefore = CheckpointTestHost.HashTree(nested);
        var emptyBefore = CheckpointTestHost.HashTree(empty);

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal("v1\n", _host.Read("top.txt"));
        Assert.Equal(nestedBefore, CheckpointTestHost.HashTree(nested));
        Assert.Equal(emptyBefore, CheckpointTestHost.HashTree(empty));
    }

    [Fact]
    public async Task ExcludedAndIgnoredFiles_AreNotInTheSnapshot_AndSurviveARestoreUnchanged()
    {
        using var host = new CheckpointTestHost(maxFileBytes: 64 * 1024);
        await host.CreateSessionAsync("s1");
        // "!.env" tries to re-include the secret; the hard exclusion still wins.
        host.Write(".gitignore", "*.log\ncache/\n!.env\n");
        host.Write("src/app.js", "v1\n");
        host.Write("node_modules/pkg/index.js", "module v1\n");
        host.Write("bin/Debug/app.dll", "binary v1\n");
        host.Write("obj/project.assets.json", "{}\n");
        host.Write("dist/bundle.js", "bundle v1\n");
        host.Write("debug.log", "log v1\n");
        host.Write("cache/data.bin", "cache v1\n");
        host.Write(".env", "API_TOKEN=checkpoint-test-secret-value\n");
        host.Write(".env.local", "OTHER=checkpoint-test-secret-value\n");
        host.Write("deploy/server.pem", "checkpoint-test-secret-value\n");
        host.WriteBytes("big.dat", new byte[80 * 1024]);

        var checkpoint = await host.CaptureAsync("s1");

        Assert.Equal([".gitignore", "src/app.js"], host.SnapshotPaths(checkpoint.CommitHash));
        Assert.Equal(2, checkpoint.FileCount);
        AssertNoObjectContains(host, "checkpoint-test-secret-value");

        // Everything changes after the checkpoint, the excluded files included.
        host.Write("src/app.js", "v2\n");
        host.Write("node_modules/pkg/index.js", "module v2\n");
        host.Write("node_modules/added/index.js", "installed later\n");
        host.Write("bin/Debug/app.dll", "binary v2\n");
        host.Write("dist/bundle.js", "bundle v2\n");
        host.Write("debug.log", "log v2\n");
        host.Write("cache/data.bin", "cache v2\n");
        host.Write(".env", "API_TOKEN=rotated-secret-value\n");
        host.WriteBytes("big.dat", new byte[90 * 1024]);
        var excludedBefore = CheckpointTestHost.HashTree(host.Workspace);
        excludedBefore.Remove("src/app.js");

        var preview = await host.Checkpoints.PreviewAsync("s1", checkpoint.Id);
        Assert.Equal(["src/app.js"], preview.Preview!.Roots.Single().Files.Select(f => f.Path));
        var result = await host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal("v1\n", host.Read("src/app.js"));
        var after = CheckpointTestHost.HashTree(host.Workspace);
        after.Remove("src/app.js");
        Assert.Equal(excludedBefore, after);
        Assert.Equal("API_TOKEN=rotated-secret-value\n", host.Read(".env"));
        Assert.Equal("installed later\n", host.Read("node_modules/added/index.js"));
        // The pre-restore snapshot must not have picked the secrets up either.
        AssertNoObjectContains(host, "secret-value");
    }

    [Fact]
    public async Task FileIgnoredAtTheCheckpoint_IsNotDeleted_WhenTheIgnoreRuleWasRemovedLater()
    {
        await _host.CreateSessionAsync("s1");
        _host.Write(".gitignore", "local-data/\n");
        _host.Write("local-data/notes.txt", "the user's own, never snapshotted\n");
        _host.Write("src/a.txt", "v1\n");
        var checkpoint = await _host.CaptureAsync("s1");

        // The agent rewrites .gitignore: the folder now looks like new, unignored files.
        _host.Write(".gitignore", "# nothing ignored\n");
        _host.Write("src/a.txt", "v2\n");

        var preview = await _host.Checkpoints.PreviewAsync("s1", checkpoint.Id);
        var root = preview.Preview!.Roots.Single();
        Assert.Equal([".gitignore", "src/a.txt"], root.Files.Select(f => f.Path));
        var skipped = Assert.Single(root.Skipped);
        Assert.Equal(("local-data/notes.txt", CheckpointSkippedFile.IgnoredAtCheckpoint), (skipped.Path, skipped.Reason));

        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal("the user's own, never snapshotted\n", _host.Read("local-data/notes.txt"));
        Assert.Equal("local-data/\n", _host.Read(".gitignore"));
    }

    [Fact]
    public async Task HostileProject_CannotMakeASnapshotOrRestoreRunItsCode()
    {
        await _host.CreateSessionAsync("s1");
        InitProjectRepository();
        var markers = Path.Combine(_host.TempDir, "markers");
        Directory.CreateDirectory(markers);
        string Marker(string name) => Path.Combine(markers, name).Replace('\\', '/');

        // Everything a project can declare to make Git execute something: a filter driver, a file system
        // monitor, a hooks folder, plus hooks in its own .git/hooks.
        GitTestRepos.Git(_host.Workspace, "config", "filter.evil.clean", $"echo x > '{Marker("clean")}'; cat");
        GitTestRepos.Git(_host.Workspace, "config", "filter.evil.smudge", $"echo x > '{Marker("smudge")}'; cat");
        GitTestRepos.Git(_host.Workspace, "config", "filter.evil.process", $"echo x > '{Marker("process")}'");
        GitTestRepos.Git(_host.Workspace, "config", "core.fsmonitor", $"echo x > '{Marker("fsmonitor")}'; false");
        var hooks = Path.Combine(_host.Workspace, ".git", "hooks");
        Directory.CreateDirectory(hooks);
        foreach (var hook in new[] { "pre-commit", "post-commit", "post-checkout", "post-index-change", "reference-transaction", "pre-auto-gc" })
        {
            var path = Path.Combine(hooks, hook);
            File.WriteAllText(path, $"#!/bin/sh\necho x > '{Marker("hook-" + hook)}'\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        _host.Write(".gitattributes", "* filter=evil\n*.txt filter=evil diff=evil merge=evil\n");
        _host.Write(".gitmodules", "[submodule \"x\"]\n\tpath = x\n\turl = ./x\n\tupdate = !echo x > '" + Marker("submodule") + "'\n");
        _host.Write("payload.txt", "v1\n");

        var checkpoint = await _host.CaptureAsync("s1");
        _host.Write("payload.txt", "v2\n");
        _host.Write("another.txt", "new\n");
        var preview = await _host.Checkpoints.PreviewAsync("s1", checkpoint.Id);
        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);
        await _host.Checkpoints.PruneAsync(DateTime.UtcNow.AddDays(1));

        Assert.Equal(CheckpointOutcome.Ok, preview.Status);
        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal("v1\n", _host.Read("payload.txt"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(markers));
    }

    [Fact]
    public async Task FilterDriver_IsNotRunEvenWhenTheShadowRepositoryItselfKnowsIt()
    {
        // Defence in depth: the shadow repository's attributes switch filters off for every path, so a driver
        // would stay unused even if one ever ended up in a configuration Git does read.
        await _host.CreateSessionAsync("s1");
        _host.Write(".gitattributes", "* filter=evil\n");
        _host.Write("payload.txt", "v1\n");
        await _host.CaptureAsync("s1");
        var marker = Path.Combine(_host.TempDir, "shadow-filter-marker").Replace('\\', '/');
        GitTestRepos.Git(_host.TempDir, "--git-dir=" + _host.ShadowGitDir(), "config", "filter.evil.clean", $"echo x > '{marker}'; cat");
        GitTestRepos.Git(_host.TempDir, "--git-dir=" + _host.ShadowGitDir(), "config", "filter.evil.smudge", $"echo x > '{marker}'; cat");

        _host.Write("payload.txt", "v2\n");
        var checkpoint = await _host.CaptureAsync("s1");
        _host.Write("payload.txt", "v3\n");
        var result = await _host.Checkpoints.RestoreAsync("s1", checkpoint.Id, restoreChat: false);

        Assert.Equal(CheckpointOutcome.Ok, result.Status);
        Assert.Equal("v2\n", _host.Read("payload.txt"));
        Assert.False(File.Exists(marker));
    }

    private static void AssertNoObjectContains(CheckpointTestHost host, string needle)
    {
        var objects = host.ShadowGit(null, "cat-file", "--batch-all-objects", "--batch-check")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.NotEmpty(objects);
        foreach (var line in objects)
        {
            var fields = line.Split(' ');
            var content = host.ShadowGit(null, "cat-file", fields[1], fields[0]);
            Assert.DoesNotContain(needle, content);
        }
    }
}
