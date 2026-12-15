using EsCode.Application.Interfaces;
using EsCode.Infrastructure.Git;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Git;

/// <summary>
/// Git panel on Windows: hardened reads do not read the system/global config, so the Git installer's
/// <c>core.autocrlf=true</c> was lost and every CRLF file showed as changed (the whole file removed and added again).
/// Hardened reads now keep the harmless part of the user's config (<see cref="GitUserSettingsSnapshot"/>).
/// </summary>
public sealed class GitUserSettingsSnapshotTests : IDisposable
{
    private readonly GitTestRepos _repos = new();
    private readonly AgentTestHost _host = new();

    public void Dispose()
    {
        GitUserSettingsSnapshot.SourceForTests.Value = null;
        _host.Dispose();
        _repos.Dispose();
    }

    [Fact]
    public void Render_KeepsOnlySettingsThatNeverRunACommand()
    {
        var text = GitUserSettingsSnapshot.Render(
        [
            ("core.autocrlf", "true"),
            ("core.editor", "evil"),
            ("core.sshCommand", "evil"),
            ("core.hooksPath", "/tmp/hooks"),
            ("core.fsmonitor", "evil"),
            ("alias.st", "!evil"),
            ("credential.helper", "evil"),
            ("filter.other.clean", "evil"),
            ("filter.lfs.process", "git-lfs filter-process"),
            ("filter.lfs.smudge", "git-lfs smudge -- %f"),
            ("filter.lfs.clean", "git-lfs clean -- %f"),
            ("safe.directory", "C:/repos/a"),
            ("safe.directory", "C:/repos/b \"quoted\"")
        ]);

        Assert.Contains("autocrlf = \"true\"", text);
        Assert.Contains("directory = \"C:/repos/a\"", text);
        Assert.Contains("directory = \"C:/repos/b \\\"quoted\\\"\"", text);
        Assert.Contains("[filter \"lfs\"]\n\tclean = \"git-lfs clean -- %f\"\n\trequired = false\n", text);
        Assert.DoesNotContain("evil", text);
        Assert.DoesNotContain("hooks", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("smudge", text);
        Assert.DoesNotContain("filter-process", text);
    }

    [Fact]
    public void Render_DropsANonStandardLfsCleanCommandAndMultiLineValues()
    {
        var text = GitUserSettingsSnapshot.Render([("filter.lfs.clean", "/tmp/evil clean -- %f"), ("core.eol", "crlf\n[core]\nhooksPath=x")]);
        Assert.Equal(string.Empty, text);
    }

    [Fact]
    public async Task Status_WithTheUsersAutocrlf_DoesNotReportCrlfFilesAsChanged()
    {
        var repo = _repos.ApiPath;
        // The fixture pins autocrlf=false in the repository; a clone on Windows has no such line.
        GitTestRepos.Git(repo, "config", "--unset", "core.autocrlf");
        CommitAsOnWindows(repo, "Migration.cs");
        // Something else (an IDE, a pull) touched the file: git now looks at its content instead of the cached stat.
        File.SetLastWriteTimeUtc(Path.Combine(repo, "Migration.cs"), DateTime.UtcNow.AddMinutes(5));
        var git = _host.Get<IGitService>();

        // Without the user's setting (the bug): the whole file shows as changed.
        GitUserSettingsSnapshot.SourceForTests.Value = [];
        var without = await git.GetStatusAsync(repo);
        Assert.Contains(without.Changes, c => c.RelativePath == "Migration.cs");

        // With the user's system config as Git for Windows installs it: nothing changed.
        GitUserSettingsSnapshot.SourceForTests.Value = [("core.autocrlf", "true")];
        var with = await git.GetStatusAsync(repo);
        Assert.DoesNotContain(with.Changes, c => c.RelativePath == "Migration.cs");
    }

    [Fact]
    public async Task RepositoryConfig_StillWinsOverTheUsersSetting()
    {
        var repo = _repos.ApiPath;
        CommitAsOnWindows(repo, "Lf.cs");
        GitTestRepos.Git(repo, "config", "core.autocrlf", "false");
        File.SetLastWriteTimeUtc(Path.Combine(repo, "Lf.cs"), DateTime.UtcNow.AddMinutes(5));

        GitUserSettingsSnapshot.SourceForTests.Value = [("core.autocrlf", "true")];
        var status = await _host.Get<IGitService>().GetStatusAsync(repo);

        // The repository says autocrlf=false, and plain git would honour it: the CRLF file differs from the LF blob.
        Assert.Contains(status.Changes, c => c.RelativePath == "Lf.cs");
    }

    [Fact]
    public async Task BaseFile_IsTheIndexVersionForUnstagedAndHeadForStaged()
    {
        var repo = _repos.ApiPath;
        var git = _host.Get<IGitService>();
        File.WriteAllText(Path.Combine(repo, "api.txt"), "api v2\n");
        Assert.Equal("api v1\n", await git.GetFileAtBaseAsync(repo, "api.txt", staged: false));

        GitTestRepos.Git(repo, "add", "api.txt");
        File.WriteAllText(Path.Combine(repo, "api.txt"), "api v3\n");
        Assert.Equal("api v2\n", await git.GetFileAtBaseAsync(repo, "api.txt", staged: false));
        Assert.Equal("api v1\n", await git.GetFileAtBaseAsync(repo, "api.txt", staged: true));

        File.WriteAllText(Path.Combine(repo, "new.txt"), "new\n");
        Assert.Equal(string.Empty, await git.GetFileAtBaseAsync(repo, "new.txt", staged: false));
    }

    /// <summary>A file with CRLF line endings committed the way Git for Windows does it (LF in the repository).</summary>
    private static void CommitAsOnWindows(string repo, string name)
    {
        File.WriteAllText(Path.Combine(repo, name), "class A\r\n{\r\n}\r\n");
        GitTestRepos.Git(repo, "-c", "core.autocrlf=true", "add", name);
        GitTestRepos.Git(repo, "-c", "core.autocrlf=true", "commit", "-q", "-m", "crlf file");
    }
}
