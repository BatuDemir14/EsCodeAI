using EsCode.Infrastructure.Terminal;

namespace EsCode.Tests.Terminal;

public sealed class PlatformShellTests
{
    [Fact]
    public void Windows_RunsCommandThroughNonInteractivePowerShell()
    {
        var psi = PlatformShell.CreateStartInfo("echo hi", "C:\\ws", isWindows: true);

        Assert.Equal("powershell.exe", psi.FileName);
        Assert.Equal(new[] { "-NoProfile", "-NonInteractive", "-Command", PlatformShell.WindowsUtf8Prefix + "echo hi" }, psi.ArgumentList);
        Assert.StartsWith("[Console]::OutputEncoding", psi.ArgumentList[3], StringComparison.Ordinal);
        Assert.Equal("C:\\ws", psi.WorkingDirectory);
        Assert.Equal("PowerShell", PlatformShell.DisplayNameFor(isWindows: true));
    }

    [Fact]
    public void MacOsAndLinux_RunCommandThroughPosixShell()
    {
        var psi = PlatformShell.CreateStartInfo("echo hi", "/ws", isWindows: false);

        Assert.Equal("/bin/sh", psi.FileName);
        Assert.Equal(new[] { "-c", "echo hi" }, psi.ArgumentList);
        Assert.Equal("/ws", psi.WorkingDirectory);
        Assert.DoesNotContain("PowerShell", PlatformShell.DisplayNameFor(isWindows: false));
    }

    [Fact]
    public void StartInfo_RedirectsOutputWithoutShellExecute()
    {
        var psi = PlatformShell.CreateStartInfo("echo hi", Path.GetTempPath());

        Assert.True(psi.RedirectStandardOutput);
        Assert.True(psi.RedirectStandardError);
        Assert.False(psi.UseShellExecute);
        Assert.Equal(OperatingSystem.IsWindows() ? "powershell.exe" : "/bin/sh", psi.FileName);
    }
}
