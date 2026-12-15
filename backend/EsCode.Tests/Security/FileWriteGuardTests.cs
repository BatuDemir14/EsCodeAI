using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Security;

/// <summary>Issue #52, rule 1: the new-vs-existing decision of write_file/batch_write_files by real path.</summary>
public sealed class FileWriteGuardTests : IDisposable
{
    private readonly AgentTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private async Task<ToolExecutionRecord> CallAsync(string tool, string args, string turnId = "turn-1")
    {
        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");
        var settings = await _host.Get<ISettingsService>().GetSettingsAsync();
        return await _host.Get<IToolBroker>().ExecuteToolAsync(
            new LlmToolCall("c1", tool, args),
            new ToolExecutionContext(_host.Workspace, mode, settings, "sess-guard", turnId));
    }

    [Fact]
    public async Task NewFile_IsCreated_ExistingFile_IsRefusedWithoutChange()
    {
        _host.WriteFile("src/a.js", "original");

        var created = await CallAsync("write_file", """{"path":"src/b.js","content":"new"}""");
        var refused = await CallAsync("write_file", """{"path":"src/a.js","content":""}""");

        Assert.True(created.Success);
        Assert.False(refused.Allowed);
        Assert.Contains("already exists", refused.ResultContent);
        Assert.Equal("original", _host.ReadFile("src/a.js"));
    }

    [Fact]
    public async Task Batch_WithOneExistingPath_WritesNothing()
    {
        _host.WriteFile("src/a.js", "original");

        var result = await CallAsync("batch_write_files", """{"files":[{"path":"src/new.js","content":"x"},{"path":"src/a.js","content":"y"}]}""");

        Assert.False(result.Allowed);
        Assert.False(File.Exists(Path.Combine(_host.Workspace, "src", "new.js")));
        Assert.Equal("original", _host.ReadFile("src/a.js"));
    }

    [Fact]
    public async Task OtherCase_OnACaseInsensitiveFileSystem_IsTheSameFile()
    {
        _host.WriteFile("package.json", "{}");
        bool caseInsensitive = File.Exists(Path.Combine(_host.Workspace, "PACKAGE.JSON"));
        if (!caseInsensitive) return; // Linux: a differently cased name is a different, new file

        var result = await CallAsync("write_file", """{"path":"Package.Json","content":"{ \"name\": \"x\" }"}""");

        Assert.False(result.Allowed);
        Assert.Equal("{}", _host.ReadFile("package.json"));
    }

    [Fact]
    public async Task Symlink_ToAnExistingFile_IsRefused()
    {
        if (OperatingSystem.IsWindows()) return; // creating symlinks needs extra rights on Windows
        _host.WriteFile("real.txt", "real");
        File.CreateSymbolicLink(Path.Combine(_host.Workspace, "link.txt"), Path.Combine(_host.Workspace, "real.txt"));
        File.CreateSymbolicLink(Path.Combine(_host.Workspace, "dangling.txt"), Path.Combine(_host.Workspace, "missing.txt"));

        var viaLink = await CallAsync("write_file", """{"path":"link.txt","content":"overwritten"}""");
        var viaDangling = await CallAsync("write_file", """{"path":"dangling.txt","content":"x"}""");

        Assert.False(viaLink.Allowed);
        Assert.False(viaDangling.Allowed);
        Assert.Equal("real", _host.ReadFile("real.txt"));
    }

    [Fact]
    public async Task SymlinkedFolder_IsMatchedOnItsRealPath_ForProtectedFiles()
    {
        if (OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(Path.Combine(_host.Workspace, ".github", "workflows"));
        Directory.CreateSymbolicLink(Path.Combine(_host.Workspace, "ci"), Path.Combine(_host.Workspace, ".github", "workflows"));

        // No one is connected to approve: the protected (workflow) file is refused.
        var result = await CallAsync("write_file", """{"path":"ci/release.yml","content":"on: push"}""");

        Assert.False(result.Allowed);
        Assert.Contains("ci-workflow", result.ResultContent);
        Assert.False(File.Exists(Path.Combine(_host.Workspace, ".github", "workflows", "release.yml")));
    }

    [Fact]
    public async Task OwnNewFile_OnlyCountsWithinItsTurn()
    {
        var first = await CallAsync("write_file", """{"path":"notes.md","content":"one"}""", turnId: "t1");
        var sameTurn = await CallAsync("write_file", """{"path":"notes.md","content":"two"}""", turnId: "t1");
        var nextTurn = await CallAsync("write_file", """{"path":"notes.md","content":"three"}""", turnId: "t2");

        Assert.True(first.Success);
        Assert.True(sameTurn.Success, sameTurn.ResultContent);
        Assert.False(nextTurn.Allowed);
        Assert.Equal("two", _host.ReadFile("notes.md"));
    }

    [Fact]
    public async Task EditOfProtectedContent_WithNoOneToApprove_IsRefusedAndTheFileStays()
    {
        _host.WriteFile(".env", "KEY=1\n");

        var result = await CallAsync("edit_file", """{"path":".env","target":"KEY=1","replacement":"KEY=2"}""");

        Assert.False(result.Allowed);
        Assert.Contains("env-file", result.ResultContent);
        Assert.Equal("KEY=1\n", _host.ReadFile(".env"));
    }
}
