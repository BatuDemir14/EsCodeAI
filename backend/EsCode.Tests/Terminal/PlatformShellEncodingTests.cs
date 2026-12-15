using System.Diagnostics;
using System.Text;
using EsCode.Infrastructure.Terminal;

namespace EsCode.Tests.Terminal;

/// <summary>
/// Terminal output is read as UTF-8. Windows PowerShell 5.1 writes redirected output in the console's code page,
/// which on a Turkish Windows is OEM 857, not UTF-8: without an explicit UTF-8 console encoding every ğ, ş and İ
/// the agent or the user saw came back as a replacement character (issue #58).
/// </summary>
public sealed class PlatformShellEncodingTests
{
    private const string Turkish = "ğüşıöç ĞÜŞİÖÇ";

    [Fact]
    public async Task RealShell_ReturnsNonAsciiOutputAsUtf8()
    {
        var command = OperatingSystem.IsWindows() ? $"Write-Output '{Turkish}'" : $"echo '{Turkish}'";
        var psi = PlatformShell.CreateStartInfo(command, Path.GetTempPath());

        var (exitCode, output) = await RunAsync(psi);

        Assert.Equal(0, exitCode);
        Assert.Contains(Turkish, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Windows_OutputIsUtf8EvenUnderTheTurkishOemCodePage()
    {
        if (!OperatingSystem.IsWindows()) return;

        // The same PowerShell start as PlatformShell's, but inside a console switched to code page 857 first,
        // which is what the console of a Turkish Windows starts with.
        var shell = PlatformShell.CreateStartInfo($"Write-Output '{Turkish}'", Path.GetTempPath());
        var quoted = string.Join(' ', shell.ArgumentList.Select(a => '"' + a + '"'));
        var psi = new ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/d /s /c \"chcp 857 >nul & {shell.FileName} {quoted}\"",
            WorkingDirectory = shell.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        var (exitCode, output) = await RunAsync(psi);

        Assert.Equal(0, exitCode);
        Assert.Contains(Turkish, output, StringComparison.Ordinal);
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(ProcessStartInfo psi)
    {
        using var process = Process.Start(psi)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await stdout + await stderr);
    }
}
