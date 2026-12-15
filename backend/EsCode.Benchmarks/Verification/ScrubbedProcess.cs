using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace EsCode.Benchmarks.Verification;

/// <summary>
/// Starts a child process from an argument array (no shell), with a timeout that kills the whole process
/// tree, and with an environment built from scratch: only what a toolchain needs to start is passed on, so
/// API keys, tokens and the rest of the caller's environment never reach code the agent wrote.
/// This is not a sandbox: the process still runs as the current user, with that user's file and network access.
/// </summary>
public static class ScrubbedProcess
{
    private const int MaxCapturedChars = 20_000;

    /// <summary>Variables copied from the runner's environment; everything else is dropped.</summary>
    private static readonly string[] PassedThrough =
    [
        "PATH", "PATHEXT", "SystemRoot", "SystemDrive", "windir", "ComSpec",
        "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE"
    ];

    public static Task<ProcessOutcome> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        string scratchDirectory,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo { FileName = fileName, WorkingDirectory = workingDirectory };
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }
        return RunAsync(psi, scratchDirectory, timeout, ct);
    }

    /// <summary>Runs a prepared start info (file, argument list, working directory); everything else is set here.</summary>
    public static async Task<ProcessOutcome> RunAsync(
        ProcessStartInfo psi,
        string scratchDirectory,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.RedirectStandardInput = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;
        ApplyEnvironment(psi.Environment, scratchDirectory);

        var stopwatch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or DirectoryNotFoundException)
        {
            return new ProcessOutcome(false, -1, string.Empty, ex.Message, false, stopwatch.ElapsedMilliseconds);
        }

        process.StandardInput.Close();
        var stdOut = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stdErr = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            timedOut = true;
            KillTree(process);
        }

        // A killed tree may leave a grandchild holding the pipes open for a moment.
        await Task.WhenAny(Task.WhenAll(stdOut, stdErr), Task.Delay(2000, CancellationToken.None));
        stopwatch.Stop();
        ct.ThrowIfCancellationRequested();

        return new ProcessOutcome(
            true,
            timedOut ? -1 : process.ExitCode,
            Cap(stdOut.IsCompletedSuccessfully ? stdOut.Result : string.Empty),
            Cap(stdErr.IsCompletedSuccessfully ? stdErr.Result : string.Empty),
            timedOut,
            stopwatch.ElapsedMilliseconds);
    }

    /// <summary>Replaces the inherited environment with the scrubbed one.</summary>
    public static void ApplyEnvironment(IDictionary<string, string?> environment, string scratchDirectory)
    {
        var kept = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in PassedThrough)
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(value))
            {
                kept[name] = value;
            }
        }

        environment.Clear();
        foreach (var (name, value) in kept)
        {
            environment[name] = value;
        }

        foreach (var name in new[] { "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "TMPDIR", "TEMP", "TMP" })
        {
            environment[name] = scratchDirectory;
        }
        environment["LANG"] = "C.UTF-8";
        environment["PYTHONDONTWRITEBYTECODE"] = "1";
        environment["PYTHONIOENCODING"] = "utf-8";
        environment["NO_COLOR"] = "1";
        environment["CI"] = "true";
    }

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already gone.
        }
    }

    private static string Cap(string text) =>
        text.Length <= MaxCapturedChars ? text : string.Concat("...", text.AsSpan(text.Length - MaxCapturedChars));
}
