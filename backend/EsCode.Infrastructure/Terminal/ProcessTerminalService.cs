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
        "git branch", "dotnet --info", "dotnet --version", "dotnet --list-sdks", "node -v", "npm -v",
        "python --version", "echo ", "Write-Output", "pwd", "Get-Location"
    };

    private static readonly string[] SafeBuildPrefixes =
    {
        "dotnet build", "dotnet test", "npm run build", "npm test", "npm run typecheck", "npm run lint",
        "npx tsc --noEmit", "node --check", "python -m py_compile", "pytest"
    };

    private static readonly string[] DevServerPatterns =
    {
        "npm run dev", "npm start", "yarn dev", "pnpm dev", "npx next dev", "next dev",
        "npx vite", "dotnet watch", "python -m http.server", "uvicorn ", "flask run"
    };

    public ProcessTerminalService(IWorkspaceService workspaceService)
    {
        _workspaceService = workspaceService;
    }

    public bool IsReadOnlyCommand(string commandLine)
    {
        var trimmed = (commandLine ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return true;
        if (ContainsShellChaining(trimmed)) return false;
        return ReadOnlyPrefixes.Any(p => trimmed.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsSafeBuildOrCheckCommand(string commandLine)
    {
        var trimmed = (commandLine ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || ContainsShellChaining(trimmed)) return false;
        return SafeBuildPrefixes.Any(p => trimmed.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsLongRunningDevServerCommand(string commandLine)
    {
        var trimmed = (commandLine ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;
        if (trimmed.Contains("vite build", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("next build", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return DevServerPatterns.Any(p => trimmed.StartsWith(p, StringComparison.OrdinalIgnoreCase));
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

        bool isDevServerProbe = IsLongRunningDevServerCommand(commandLine);
        int effectiveTimeoutSec = isDevServerProbe
            ? 8 // 8-second startup smoke-probe so foreground dev servers never hang the Agent loop!
            : Math.Clamp(timeoutSeconds, 2, 300);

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

        // Force non-interactive CI mode so CLI wizards / test runners never hang waiting for keyboard input
        psi.Environment["CI"] = "true";
        psi.Environment["npm_config_yes"] = "true";
        psi.Environment["NEXT_TELEMETRY_DISABLED"] = "1";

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
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(effectiveTimeoutSec));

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
        // Wait briefly for stdout/stderr pipes to drain; killed dev-server child trees may hold handles open
        await Task.WhenAny(Task.WhenAll(outTask, errTask), Task.Delay(1500, CancellationToken.None));
        var stdOut = outTask.IsCompletedSuccessfully ? await outTask : string.Empty;
        var stdErr = errTask.IsCompletedSuccessfully ? await errTask : string.Empty;

        // If a long-running dev server stayed alive for 8 seconds without crashing, report smoke-probe success!
        if (isDevServerProbe && timedOut)
        {
            var probeMsg = "[Dev-Server Smoke Probe: Server stayed healthy for 8s without startup crash; stopped probe cleanly so terminal does not block. Do NOT re-run this dev server command. Run 'npm run build' to verify full TypeScript/Vite compilation.]\n" + stdOut;
            return new TerminalCommandResult
            {
                ExitCode = 0,
                StdOut = Truncate(probeMsg, 16000),
                StdErr = Truncate(stdErr, 8000),
                DurationMs = sw.ElapsedMilliseconds,
                TimedOut = false
            };
        }

        return new TerminalCommandResult
        {
            ExitCode = timedOut ? -1 : proc.ExitCode,
            StdOut = Truncate(stdOut, 16000),
            StdErr = Truncate(stdErr, 8000),
            DurationMs = sw.ElapsedMilliseconds,
            TimedOut = timedOut
        };
    }

    private static bool ContainsShellChaining(string cmd)
        => cmd.Contains(';') || cmd.Contains("&&") || cmd.Contains("||") || cmd.Contains('|') || cmd.Contains('>');

    private static string Truncate(string input, int maxChars)
    {
        if (string.IsNullOrEmpty(input) || input.Length <= maxChars) return input;
        return input[..maxChars] + "\n... (output truncated)";
    }
}
