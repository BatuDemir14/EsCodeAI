using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Infrastructure.Terminal;

namespace EsCode.Infrastructure.Hooks;

/// <summary>
/// Starts a hook: program plus argument array (no shell), or the platform shell only for a user hook that asked
/// for it. The environment is replaced by the prepared one, the event JSON goes to stdin, stdout and stderr are
/// read up to <see cref="MaxCapturedChars"/> each (the rest is drained and dropped), and on timeout or when the
/// turn is cancelled the whole process tree is killed, so no hook outlives its turn.
/// </summary>
public sealed class HookProcessRunner : IHookProcessRunner
{
    private static readonly string[] WindowsEssentials = ["SystemRoot", "SystemDrive", "windir"];

    public const int MaxCapturedChars = 16_000;
    private static readonly TimeSpan DrainGrace = TimeSpan.FromSeconds(2);

    public async Task<HookProcessResult> RunAsync(HookProcessSpec spec, CancellationToken ct = default)
    {
        var psi = spec.ShellCommandLine is not null
            ? PlatformShell.CreateStartInfo(spec.ShellCommandLine, spec.WorkingDirectory)
            : CreateDirectStartInfo(spec);
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;
        psi.Environment.Clear();
        foreach (var (name, value) in spec.Environment)
        {
            psi.Environment[name] = value;
        }

        // Windows processes (node among them) abort at start-up without these; they hold no secrets.
        if (OperatingSystem.IsWindows())
        {
            foreach (var name in WindowsEssentials)
            {
                if (!psi.Environment.ContainsKey(name) && Environment.GetEnvironmentVariable(name) is { } value)
                {
                    psi.Environment[name] = value;
                }
            }
        }

        var stopwatch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = psi };
        try
        {
            if (ct.IsCancellationRequested) return new HookProcessResult(null, string.Empty, string.Empty, false, 0, "Tur iptal edildi.");
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or PlatformNotSupportedException)
        {
            return new HookProcessResult(null, string.Empty, string.Empty, false, stopwatch.ElapsedMilliseconds, ex.Message);
        }

        var stdout = ReadCappedAsync(process.StandardOutput);
        var stderr = ReadCappedAsync(process.StandardError);
        var stdin = WriteInputAsync(process, spec.StandardInput);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(spec.Timeout);
        bool timedOut = false;
        bool cancelled = false;
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = ct.IsCancellationRequested;
            timedOut = !cancelled;
            KillTree(process);
        }

        // A killed tree, or a grandchild that kept the pipes, must not hold the turn: wait briefly, then move on.
        await Task.WhenAny(Task.WhenAll(stdout, stderr, stdin), Task.Delay(DrainGrace, CancellationToken.None));
        stopwatch.Stop();

        var outText = stdout.IsCompletedSuccessfully ? stdout.Result : string.Empty;
        var errText = stderr.IsCompletedSuccessfully ? stderr.Result : string.Empty;
        if (cancelled)
        {
            return new HookProcessResult(null, outText, errText, false, stopwatch.ElapsedMilliseconds, "Tur iptal edildi; hook sonlandırıldı.");
        }
        return new HookProcessResult(
            timedOut ? null : process.ExitCode,
            outText,
            errText,
            timedOut,
            stopwatch.ElapsedMilliseconds);
    }

    private static ProcessStartInfo CreateDirectStartInfo(HookProcessSpec spec)
    {
        var psi = new ProcessStartInfo { FileName = spec.FileName, WorkingDirectory = spec.WorkingDirectory };
        foreach (var argument in spec.Arguments)
        {
            psi.ArgumentList.Add(argument);
        }
        return psi;
    }

    private static async Task<string> ReadCappedAsync(StreamReader reader)
    {
        var kept = new StringBuilder();
        var buffer = new char[4096];
        bool truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), CancellationToken.None)) > 0)
        {
            int room = MaxCapturedChars - kept.Length;
            if (room > 0) kept.Append(buffer, 0, Math.Min(room, read));
            if (read > room) truncated = true;
        }
        if (truncated) kept.Append("\n… (çıktı kısaltıldı)");
        return kept.ToString();
    }

    private static async Task WriteInputAsync(Process process, string input)
    {
        try
        {
            var bytes = new UTF8Encoding(false).GetBytes(input);
            await process.StandardInput.BaseStream.WriteAsync(bytes);
            await process.StandardInput.BaseStream.FlushAsync();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The hook exited without reading its input; its exit code tells the story.
        }
        finally
        {
            try { process.StandardInput.Close(); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
        }
    }

    private static void KillTree(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already gone.
        }
    }
}
