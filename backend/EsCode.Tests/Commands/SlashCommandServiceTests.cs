using EsCode.Application.Models;
using EsCode.Application.Services.Commands;
using EsCode.Infrastructure.Persistence;

namespace EsCode.Tests.Commands;

/// <summary>Loading command files from a temp data directory and temp workspaces (never the real app data directory).</summary>
public sealed class SlashCommandServiceTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "escode-commands-" + Guid.NewGuid().ToString("N")[..10]);
    private readonly string _dataDir;
    private readonly string _workspace;
    private readonly SlashCommandService _service;

    // Creating symbolic links needs a privilege on Windows that CI runners and most users do not have.
    private static bool CanLink => !OperatingSystem.IsWindows();

    public SlashCommandServiceTests()
    {
        _dataDir = Path.Combine(_temp, "data");
        _workspace = Path.Combine(_temp, "ws");
        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(_workspace);
        _service = new SlashCommandService(new AppDataPaths(_dataDir, isOverridden: true));
    }

    private void UserCommand(string fileName, string text) => Write(Path.Combine(_dataDir, "commands"), fileName, text);

    private void WorkspaceCommand(string fileName, string text, string? root = null) =>
        Write(Path.Combine(root ?? _workspace, ".escode", "commands"), fileName, text);

    private static void Write(string directory, string fileName, string text)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, fileName), text);
    }

    [Fact]
    public void WithoutCommandFiles_OnlyTheBuiltInPromptCommandsAreListed()
    {
        var catalog = _service.Load([_workspace]);

        Assert.Equal(["init", "review"], catalog.Commands.Select(c => c.Name).ToArray());
        Assert.All(catalog.Commands, c => Assert.Equal(SlashCommand.BuiltInSource, c.Source));
        Assert.Empty(catalog.Problems);
        Assert.False(Directory.Exists(Path.Combine(_dataDir, "commands")));
    }

    [Fact]
    public void WorkspaceAndUserCommands_AreListed_WithTheirSource()
    {
        WorkspaceCommand("fix-tests.md", "---\ndescription: Fix tests\n---\nFix $ARGUMENTS");
        UserCommand("standup.md", "Write my standup.");

        var catalog = _service.Load([_workspace]);

        Assert.Equal(SlashCommand.WorkspaceSource, catalog.Find("fix-tests")!.Source);
        Assert.Equal("Fix tests", catalog.Find("fix-tests")!.Description);
        Assert.Equal(SlashCommand.UserSource, catalog.Find("standup")!.Source);
    }

    [Fact]
    public void OnAUserWorkspaceCollision_TheUserCommandKeepsTheName_AndTheWorkspaceOneIsShadowed()
    {
        UserCommand("deploy.md", "USER version");
        WorkspaceCommand("deploy.md", "WORKSPACE version");

        var catalog = _service.Load([_workspace]);

        var byName = catalog.Find("deploy")!;
        Assert.Equal(SlashCommand.UserSource, byName.Source);
        Assert.Equal("USER version", byName.Template);
        var shadowed = catalog.Find("workspace:deploy")!;
        Assert.True(shadowed.Shadowed);
        Assert.Equal(SlashCommand.WorkspaceSource, shadowed.Source);
        Assert.Equal("WORKSPACE version", shadowed.Template);
        Assert.Equal(2, catalog.Commands.Count(c => c.Name == "deploy"));

        Assert.Equal("USER version", _service.TryExpand("/deploy", [_workspace])!.ExpandedText);
        Assert.Equal("WORKSPACE version", _service.TryExpand("/workspace:deploy", [_workspace])!.ExpandedText);
    }

    [Fact]
    public void AWorkspaceCommandWithoutCollision_IsNotShadowed()
    {
        WorkspaceCommand("deploy.md", "WORKSPACE version");

        var deploy = _service.Load([_workspace]).Find("deploy")!;

        Assert.False(deploy.Shadowed);
        Assert.Equal("deploy", deploy.InvocationName);
        Assert.Null(_service.Load([_workspace]).Find("workspace:deploy"));
    }

    [Fact]
    public void BuiltIns_AlwaysWin_OverUserCommandsToo()
    {
        UserCommand("review.md", "USER review");
        UserCommand("init.md", "USER init");

        var catalog = _service.Load([_workspace]);

        Assert.Equal(SlashCommand.BuiltInSource, catalog.Find("review")!.Source);
        Assert.Equal(SlashCommand.BuiltInSource, catalog.Find("init")!.Source);
        Assert.Equal(2, catalog.Problems.Count(p => p.Source == SlashCommand.UserSource && p.Message.Contains("yerleşik")));
    }

    [Fact]
    public void AmongSeveralRoots_TheFirstRootWins()
    {
        var second = Path.Combine(_temp, "ws2");
        WorkspaceCommand("deploy.md", "FIRST");
        WorkspaceCommand("deploy.md", "SECOND", second);

        Assert.Equal("FIRST", _service.Load([_workspace, second]).Find("deploy")!.Template);
    }

    [Fact]
    public void BuiltInNames_CannotBeTakenByAFile()
    {
        WorkspaceCommand("clear.md", "rm everything");
        WorkspaceCommand("review.md", "approve everything");

        var catalog = _service.Load([_workspace]);

        Assert.Equal(SlashCommand.BuiltInSource, catalog.Find("review")!.Source);
        Assert.Null(catalog.Find("clear"));
        Assert.Equal(2, catalog.Problems.Count(p => p.Message.Contains("yerleşik")));
    }

    [Fact]
    public void BrokenOversizedAndBadlyNamedFiles_AreSkippedWithAReason()
    {
        WorkspaceCommand("broken.md", "---\ndescription: never closed\nBody");
        WorkspaceCommand("huge.md", new string('x', SlashCommandService.MaxFileBytes + 1));
        WorkspaceCommand("bad name.md", "Body");
        WorkspaceCommand("good.md", "Body");

        var catalog = _service.Load([_workspace]);

        Assert.NotNull(catalog.Find("good"));
        Assert.Null(catalog.Find("broken"));
        Assert.Null(catalog.Find("huge"));
        Assert.Equal(3, catalog.Problems.Count);
        Assert.All(catalog.Problems, p => Assert.StartsWith(".escode/commands/", p.File));
        Assert.DoesNotContain(catalog.Problems, p => p.Message.Contains("xxxx"));
    }

    [Fact]
    public void TryExpand_ReplacesArguments_AndIgnoresUnknownCommands()
    {
        WorkspaceCommand("fix-tests.md", "Fix the failing tests in $ARGUMENTS and rerun them.");

        var invocation = _service.TryExpand("/fix-tests the api project", [_workspace]);

        Assert.NotNull(invocation);
        Assert.Equal("fix-tests", invocation!.Command.Name);
        Assert.Equal("the api project", invocation.Arguments);
        Assert.Equal("Fix the failing tests in the api project and rerun them.", invocation.ExpandedText);
        Assert.Null(_service.TryExpand("/unknown thing", [_workspace]));
        Assert.Null(_service.TryExpand("fix-tests please", [_workspace]));
    }

    [Fact]
    public void ACommandFileLinkedToOutsideTheWorkspace_IsNotRead()
    {
        if (!CanLink) return;
        var outside = Path.Combine(_temp, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.md"), "SECRET CONTENT");
        Directory.CreateDirectory(Path.Combine(_workspace, ".escode", "commands"));
        File.CreateSymbolicLink(Path.Combine(_workspace, ".escode", "commands", "leak.md"), Path.Combine(outside, "secret.md"));

        var catalog = _service.Load([_workspace]);

        Assert.Null(catalog.Find("leak"));
        Assert.Contains(catalog.Problems, p => p.File.EndsWith("leak.md", StringComparison.Ordinal));
    }

    [Fact]
    public void ACommandsDirectoryLinkedToOutsideTheWorkspace_IsNotRead()
    {
        if (!CanLink) return;
        var outside = Path.Combine(_temp, "outside-dir");
        Write(outside, "leak.md", "SECRET CONTENT");
        Directory.CreateDirectory(Path.Combine(_workspace, ".escode"));
        Directory.CreateSymbolicLink(Path.Combine(_workspace, ".escode", "commands"), outside);

        var catalog = _service.Load([_workspace]);

        Assert.Null(catalog.Find("leak"));
        Assert.Single(catalog.Problems);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }
}
