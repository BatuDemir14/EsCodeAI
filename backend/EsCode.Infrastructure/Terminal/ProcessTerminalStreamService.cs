using System.Diagnostics;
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
        var psi = PlatformShell.CreateStartInfo(
            commandLine,
            string.IsNullOrWhiteSpace(workingDirectory) ? Environment.CurrentDirectory : workingDirectory);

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
