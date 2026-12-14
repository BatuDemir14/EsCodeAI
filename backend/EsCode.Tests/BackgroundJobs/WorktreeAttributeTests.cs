using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Worktrees;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>Attribute sources fail closed, Git's own <c>check-attr</c> is asked as well, and <c>.git</c> spellings are refused.</summary>
public sealed class WorktreeAttributeTests : IDisposable
{
    private readonly BackgroundJobTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private IWorktreeService Worktrees => _host.Get<IWorktreeService>();

    private async Task<(WorktreeCreation Created, JobWorktree Worktree)> CreateAsync()
    {
        var created = await Worktrees.CreateAsync(await Worktrees.InspectAsync(_host.Repo), "55555555555555555555555555555555", "öznitelik");
        return (created, new JobWorktree(_host.Repo, created.WorktreePath, created.GitDir, created.BaseCommit));
    }

    private async Task AssertRefusedAsync(JobWorktree worktree, string expected)
    {
        var ex = await Assert.ThrowsAsync<WorktreeSafetyException>(() => Worktrees.CommitAllAsync(worktree, "x"));
        Assert.Contains(expected, ex.Message);
        Assert.Equal(worktree.BaseCommit, BackgroundJobTestHost.Git(_host.Repo, "rev-parse", "HEAD"));
    }

    [Fact]
    public async Task AnAttributesFileOverTheSizeLimit_IsRefused()
    {
        var (created, worktree) = await CreateAsync();
        _host.Write(".gitattributes", "*.x filter=evil\n" + new string('#', GitAttributesReader.MaxAttributesFileBytes), created.WorktreePath);

        await AssertRefusedAsync(worktree, "çok büyük");
    }

    [Fact]
    public async Task AnAttributesFileThatIsNotUtf8_IsRefused()
    {
        var (created, worktree) = await CreateAsync();
        File.WriteAllBytes(Path.Combine(created.WorktreePath, ".gitattributes"), [0x2A, 0x20, 0xFF, 0xFE, 0x0A]);

        await AssertRefusedAsync(worktree, "UTF-8");
    }

    [Fact]
    public async Task AnUnreadableOrLinkedAttributesFile_IsRefused()
    {
        if (OperatingSystem.IsWindows()) return; // permissions and links are POSIX here
        var (created, worktree) = await CreateAsync();
        var file = Path.Combine(created.WorktreePath, "a", ".gitattributes");
        _host.Write("a/.gitattributes", "*.x filter=evil\n", created.WorktreePath);
        File.SetUnixFileMode(file, UnixFileMode.None);
        try
        {
            await AssertRefusedAsync(worktree, "okunamadı");
        }
        finally
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Delete(file);
        var target = Path.Combine(_host.BaseDir, "outside-attributes");
        File.WriteAllText(target, "*.x filter=evil\n");
        File.CreateSymbolicLink(file, target);
        await AssertRefusedAsync(worktree, "bağlantı");
    }

    [Fact]
    public async Task ADriverInADeeplyNestedAttributesFile_IsRefused_AndGitsCheckAttrFindsItOnItsOwn()
    {
        var (created, worktree) = await CreateAsync();
        _host.Write("a/b/c/d/e/.gitattributes", "*.dat filter=gizli\n", created.WorktreePath);
        _host.Write("a/b/c/d/e/veri.dat", "x\n", created.WorktreePath);

        await AssertRefusedAsync(worktree, "filter=gizli");

        var checkAttr = new GitCheckAttr(_host.Get<WorktreeGitRunner>());
        var problem = await checkAttr.FindProblemAsync(
            created.WorktreePath,
            WorktreeIntegrity.Environment(worktree),
            ["a/b/c/d/e/veri.dat", "readme.md"],
            null,
            created.BaseCommit,
            new HashSet<string>(),
            CancellationToken.None);
        Assert.Contains("a/b/c/d/e/veri.dat", problem);
        Assert.Contains("filter=gizli", problem);
    }

    [Theory]
    [InlineData("*.txt ident\n", "ident")]
    [InlineData("*.txt working-tree-encoding=UTF-16LE\n", "working-tree-encoding")]
    [InlineData("*.txt merge=ozel\n", "merge=ozel")]
    [InlineData("*.txt diff=ozel\n", "diff=ozel")]
    public async Task OtherAttributeDrivers_AreRefused(string attributes, string expected)
    {
        var (created, worktree) = await CreateAsync();
        _host.Write(".gitattributes", attributes, created.WorktreePath);

        await AssertRefusedAsync(worktree, expected);
    }

    [Fact]
    public async Task BuiltInMergeAndTextAttributes_AreAccepted()
    {
        var (created, worktree) = await CreateAsync();
        _host.Write(".gitattributes", "*.log merge=union\n*.txt text eol=lf merge=text\n*.bin binary -diff\n*.py diff=python\n", created.WorktreePath);
        _host.Write("notlar.txt", "x\n", created.WorktreePath);

        var tip = await Worktrees.CommitAllAsync(worktree, "kabul");

        Assert.NotEqual(created.BaseCommit, tip);
        Assert.Null(await Worktrees.FindUnsafeAttributesAsync(_host.Repo, created.BaseCommit, tip));
    }

    [Theory]
    [InlineData(".git")]
    [InlineData(".GIT.")]
    [InlineData(".git ")]
    [InlineData(".git. . ")]
    [InlineData(".git:stream")]
    [InlineData(".git::$DATA")]
    [InlineData(".git:$INDEX_ALLOCATION")]
    [InlineData("GIT~1")]
    [InlineData("git~4")]
    public void GitMetadataSpellings_AreCaughtWithBothSeparators(string segment)
    {
        foreach (var windows in new[] { true, false })
        {
            Assert.True(GitMetadataPath.IsGitMetadata(segment, windows));
            Assert.True(GitMetadataPath.IsGitMetadata($"src/{segment}/config", windows));
            Assert.True(GitMetadataPath.IsGitMetadata($"src\\{segment}\\config", windows));
        }
    }

    [Fact]
    public void OrdinaryNames_AreNotGitMetadata_AndColonsAreRefusedOnlyUnderWindowsRules()
    {
        foreach (var path in new[] { "src/.gitignore", ".github/workflows/ci.yml", "git/config", "a/.gitattributes", "my.git/x", "gitx~1" })
        {
            Assert.False(GitMetadataPath.IsGitMetadata(path, windowsRules: true), path);
        }
        Assert.True(GitMetadataPath.IsGitMetadata("src/dosya:akis", windowsRules: true));
        Assert.False(GitMetadataPath.IsGitMetadata("src/dosya:akis", windowsRules: false));
        Assert.False(GitMetadataPath.IsGitMetadata("C:/proje/a.txt", windowsRules: true));
    }

    [Fact]
    public async Task ALinkToGit_DoesNotLetTheAgentWriteIntoIt()
    {
        if (OperatingSystem.IsWindows()) return; // creating links needs extra rights on Windows
        Directory.CreateSymbolicLink(Path.Combine(_host.Repo, "link"), Path.Combine(_host.Repo, ".git"));
        var configBefore = File.ReadAllText(Path.Combine(_host.Repo, ".git", "config"));

        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");
        var settings = await _host.Get<ISettingsService>().GetSettingsAsync();
        foreach (var path in new[] { "link/config", "link/hooks/pre-commit" })
        {
            var record = await _host.Get<IToolBroker>().ExecuteToolAsync(
                new LlmToolCall("c1", "write_file", JsonSerializer.Serialize(new { path, content = "[core]\n\tfsmonitor = evil\n" })),
                new ToolExecutionContext(Workspace.SingleRoot(_host.Repo), mode, settings, "bg-link"));
            Assert.False(record.Success, path);
        }
        Assert.Equal(configBefore, File.ReadAllText(Path.Combine(_host.Repo, ".git", "config")));
        Assert.False(File.Exists(Path.Combine(_host.Repo, ".git", "hooks", "pre-commit")));
    }
}
