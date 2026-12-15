namespace EsCode.Application.Models;

/// <summary>
/// A hook process ready to start: program and argument array (or, for a user hook that asked for it, a command
/// line for the platform shell), working directory, the complete environment, stdin and the time limit.
/// </summary>
/// <param name="ShellCommandLine">Non-null only for a user hook with <c>"shell": true</c>.</param>
/// <param name="Environment">The whole environment of the process; nothing else is inherited.</param>
public sealed record HookProcessSpec(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? ShellCommandLine,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> Environment,
    string StandardInput,
    TimeSpan Timeout);
