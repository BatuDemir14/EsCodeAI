using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Terminal;

public sealed class ProcessTerminalService : ITerminalService
{
    private readonly IWorkspaceService _workspaceService;

    private static readonly string[] ReadOnlyPrefixes =
    {
        "dir", "ls", "Get-ChildItem", "Get-Content", "cat ", "type ", "git status", "git diff", "git log",
        "git branch", "dotnet --info", "dotnet --version", "node -v", "npm -v", "echo ", "Write-Output", "pwd", "Get-Location"
    };

    public ProcessTerminalService(IWorkspaceService workspaceService)
    {
        _workspaceService = workspaceService;
    }

    public bool IsReadOnlyCommand(string commandLine)
    {
        var trimmed = (commandLine ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return true;
        if (trimmed.Contains(';') || trimmed.Contains("&&") || trimmed.Contains('|') || trimmed.Contains('>'))
        {
            return false;
        }
        return ReadOnlyPrefixes.Any(p => trimmed.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsDeniedCommand(string commandLine, AppSettings settings)
    {
        var cmd = (commandLine ?? string.Empty).Trim();
        return settings.CommandDenylist.Any(d =>
            !string.IsNullOrWhiteSpace(d) &&
            cmd.Contains(d, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<TerminalCommandResult> RunCommandAsync(
        string workspaceRoot,
        string commandLine,
        int timeoutSeconds = 60,
        CancellationToken ct = default)
    {
        var validDir = _workspaceService.ValidateAndResolvePath(workspaceRoot, ".");
        var sw = Stopwatch.StartNew();

        bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var psi = new ProcessStartInfo
        {
            FileName = isWindows ? "powershell.exe" : "/bin/sh",
            WorkingDirectory = validDir,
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

        using var proc = new Process { StartInfo = psi };
        proc.Start();

        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 2, 300)));

        bool timedOut = false;
        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            timedOut = true;
            try { proc.Kill(entireProcessTree: true); } catch { }
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        sw.Stop();
        var stdOut = await outTask;
        var stdErr = await errTask;

        return new TerminalCommandResult
        {
            ExitCode = timedOut ? -1 : proc.ExitCode,
            StdOut = Truncate(stdOut, 16000),
            StdErr = Truncate(stdErr, 8000),
            DurationMs = sw.ElapsedMilliseconds,
            TimedOut = timedOut
        };
    }

    private static string Truncate(string input, int maxChars)
    {
        if (string.IsNullOrEmpty(input) || input.Length <= maxChars) return input;
        return input[..maxChars] + "\n... (output truncated)";
    }
}
