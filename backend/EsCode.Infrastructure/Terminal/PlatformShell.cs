using System.Diagnostics;
using System.Text;

namespace EsCode.Infrastructure.Terminal;

/// <summary>
/// The command interpreter terminal commands run in: Windows PowerShell on Windows, the POSIX shell
/// (<c>/bin/sh</c>) on macOS and Linux. Both terminal services start their processes through here so
/// the choice is made in exactly one place.
/// </summary>
public static class PlatformShell
{
    private const string WindowsShell = "powershell.exe";
    private const string PosixShell = "/bin/sh";

    /// <summary>
    /// Put in front of every Windows command. Windows PowerShell 5.1 writes redirected output in the console's code
    /// page (OEM 857 on a Turkish Windows, 437 on an English one), but the output is read as UTF-8: without this
    /// every ğ, ş and İ came back as a replacement character. UTF-8 without a byte order mark.
    /// </summary>
    public const string WindowsUtf8Prefix = "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false; ";

    /// <summary>Human-readable name of the shell on the current platform (shown to the model).</summary>
    public static string DisplayName => DisplayNameFor(OperatingSystem.IsWindows());

    public static string DisplayNameFor(bool isWindows) => isWindows ? "PowerShell" : "POSIX shell (/bin/sh)";

    /// <summary>Builds the start info that runs <paramref name="commandLine"/> in the current platform's shell.</summary>
    public static ProcessStartInfo CreateStartInfo(string commandLine, string workingDirectory)
        => CreateStartInfo(commandLine, workingDirectory, OperatingSystem.IsWindows());

    /// <summary>Platform-explicit overload so both branches can be verified on any machine.</summary>
    public static ProcessStartInfo CreateStartInfo(string commandLine, string workingDirectory, bool isWindows)
    {
        var psi = new ProcessStartInfo
        {
            FileName = isWindows ? WindowsShell : PosixShell,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (isWindows)
        {
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(WindowsUtf8Prefix + commandLine);
        }
        else
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(commandLine);
        }
        return psi;
    }
}
