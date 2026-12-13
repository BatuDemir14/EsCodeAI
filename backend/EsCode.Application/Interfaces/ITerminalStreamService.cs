namespace EsCode.Application.Interfaces;

/// <summary>Runs a shell command and reports its output line by line while it is still running.</summary>
public interface ITerminalStreamService
{
    /// <summary>
    /// Starts <paramref name="commandLine"/> in <paramref name="workingDirectory"/> (the current directory when empty)
    /// and calls <paramref name="onOutput"/> with the stream name ("stdout" or "stderr") and each line.
    /// </summary>
    /// <returns>The exit code, or <c>null</c> when the command was cancelled and its process tree killed.</returns>
    Task<int?> RunAsync(
        string? workingDirectory,
        string commandLine,
        Func<string, string, Task> onOutput,
        CancellationToken ct = default);
}
