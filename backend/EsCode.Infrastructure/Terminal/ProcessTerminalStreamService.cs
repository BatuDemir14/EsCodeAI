using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using EsCode.Application.Interfaces;

namespace EsCode.Infrastructure.Terminal;

public sealed class ProcessTerminalStreamService : ITerminalStreamService
{
    public async Task<int?> RunAsync(
        string? workingDirectory,
        string commandLine,
        Func<string, string, Task> onOutput,
        CancellationToken ct = default)
    {
        var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var psi = new ProcessStartInfo
        {
            FileName = isWindows ? "powershell.exe" : "/bin/sh",
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? Environment.CurrentDirectory : workingDirectory,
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
            psi.ArgumentList.Add(commandLine);
        }
        else
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(commandLine);
        }

        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) _ = onOutput("stdout", e.Data + "\n"); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) _ = onOutput("stderr", e.Data + "\n"); };

        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        try
        {
            await proc.WaitForExitAsync(ct);
            return proc.ExitCode;
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return null;
        }
    }
}
