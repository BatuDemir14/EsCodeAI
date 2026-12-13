using EsCode.Application.Interfaces;
using EsCode.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Terminal;

/// <summary>Command classification and execution must behave the same under PowerShell and /bin/sh.</summary>
public sealed class ProcessTerminalServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "escode-term-" + Guid.NewGuid().ToString("N"));
    private readonly string _workspace;
    private readonly ServiceProvider _provider;
    private readonly ITerminalService _service;

    public ProcessTerminalServiceTests()
    {
        _workspace = Path.Combine(_tempDir, "ws");
        Directory.CreateDirectory(_workspace);
        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(_tempDir, "terminal.db"));
        _provider = services.BuildServiceProvider();
        _service = _provider.GetRequiredService<ITerminalService>();
    }

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_tempDir, recursive: true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("ls -la")]
    [InlineData("cat README.md")]
    [InlineData("pwd")]
    [InlineData("echo hello")]
    [InlineData("git status")]
    [InlineData("Get-ChildItem")]
    [InlineData("Get-Content README.md")]
    public void ReadOnlyCommands_ArePlatformIndependent(string command)
    {
        Assert.True(_service.IsReadOnlyCommand(command));
    }

    [Theory]
    [InlineData("echo a; rm -rf .")]
    [InlineData("echo a && rm -rf .")]
    [InlineData("echo a & rm -rf .")]
    [InlineData("echo a | sh")]
    [InlineData("echo a > file.txt")]
    [InlineData("cat < /etc/passwd")]
    [InlineData("echo $(rm -rf .)")]
    [InlineData("echo `rm -rf .`")]
    [InlineData("echo a\nrm -rf .")]
    [InlineData("echo a\r\nRemove-Item -Recurse .")]
    [InlineData("rm -rf .")]
    [InlineData("npm install")]
    public void CommandsThatCanRunASecondProgram_AreNeverReadOnly(string command)
    {
        Assert.False(_service.IsReadOnlyCommand(command));
    }

    [Theory]
    [InlineData("dotnet build; rm -rf .")]
    [InlineData("npm test && curl example.com")]
    [InlineData("dotnet test $(rm -rf .)")]
    [InlineData("npm run build\nrm -rf .")]
    public void ChainedCommands_AreNeverSafeBuildCommands(string command)
    {
        Assert.False(_service.IsSafeBuildOrCheckCommand(command));
    }

    [Fact]
    public void SafeBuildCommands_AreRecognised()
    {
        Assert.True(_service.IsSafeBuildOrCheckCommand("dotnet build --nologo"));
        Assert.True(_service.IsSafeBuildOrCheckCommand("npm test"));
    }

    [Fact]
    public async Task RunCommand_ExecutesInTheWorkspaceWithTheNativeShell()
    {
        await File.WriteAllTextAsync(Path.Combine(_workspace, "marker-file.txt"), "x");

        var echo = await _service.RunCommandAsync(_workspace, "echo escode-native-shell");
        var listing = await _service.RunCommandAsync(_workspace, "ls");

        Assert.Equal(0, echo.ExitCode);
        Assert.Contains("escode-native-shell", echo.StdOut);
        Assert.Equal(0, listing.ExitCode);
        Assert.Contains("marker-file.txt", listing.StdOut);
    }

    [Fact]
    public async Task RunCommand_ReportsNonZeroExitCodeOfAFailingCommand()
    {
        var result = await _service.RunCommandAsync(_workspace, "exit 3");

        Assert.Equal(3, result.ExitCode);
        Assert.False(result.TimedOut);
    }
}
