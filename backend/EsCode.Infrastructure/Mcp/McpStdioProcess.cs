using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// The child process of a stdio MCP server: started from an argument array (no shell) with the scrubbed
/// environment of <see cref="McpProcessEnvironment"/>, stderr collected into the server's log, and killed with its
/// whole process tree on dispose. If the app itself dies, the server sees end-of-file on stdin, which ends a
/// conforming MCP server.
/// </summary>
internal sealed class McpStdioProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Task _stderrPump;
    private int _disposed;

    private McpStdioProcess(Process process, McpLogBuffer log, int maxMessageBytes)
    {
        _process = process;
        ProcessId = process.Id;
        Input = process.StandardInput.BaseStream;
        Output = new McpLineLimitedStream(process.StandardOutput.BaseStream, maxMessageBytes);
        Exited = WaitForExitAsync(process);
        _stderrPump = PumpStderrAsync(process.StandardError, log);
    }

    public int ProcessId { get; }

    /// <summary>The server's stdin (client to server).</summary>
    public Stream Input { get; }

    /// <summary>The server's stdout (server to client), with a per-message size limit.</summary>
    public Stream Output { get; }

    /// <summary>Completes with the exit code when the process ends.</summary>
    public Task<int> Exited { get; }

    public static McpStdioProcess Start(McpServerDefinition definition, string workingDirectory, McpLogBuffer log, int maxMessageBytes)
    {
        var (fileName, arguments) = McpCommandResolver.Resolve(definition.Command, definition.Args, workingDirectory);
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);

        psi.Environment.Clear();
        foreach (var (name, value) in McpProcessEnvironment.Build(definition.Env)) psi.Environment[name] = value;

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("İşlem başlatılamadı.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            process.Dispose();
            throw new McpStartException($"'{definition.Command}' çalıştırılamadı: {ex.Message}", ex);
        }

        return new McpStdioProcess(process, log, maxMessageBytes);
    }

    private static async Task<int> WaitForExitAsync(Process process)
    {
        await process.WaitForExitAsync();
        try
        {
            return process.ExitCode;
        }
        catch (InvalidOperationException)
        {
            return -1;
        }
    }

    private static async Task PumpStderrAsync(StreamReader stderr, McpLogBuffer log)
    {
        try
        {
            while (await stderr.ReadLineAsync() is { } line)
            {
                log.Add(line);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The process is gone.
        }
    }

    public void Kill()
    {
        try
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already gone.
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        // Kill first: closing stdin first lets the server exit on its own, and its children would then be re-parented
        // and escape the tree kill.
        Kill();
        try { Input.Dispose(); } catch (IOException) { }
        // WaitAsync with a timeout releases its timer as soon as the task completes; errors and timeouts are ignored.
        await ((Task)Exited).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await _stderrPump.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _process.Dispose();
    }
}
