namespace EsCode.Benchmarks.Definitions;

/// <summary>
/// How the hidden verification of a task is started: the task's toolchain executable with these arguments
/// (an argument array, never a shell line), in the workspace, after the hidden files were copied to
/// <see cref="HiddenDirectoryName"/>.
/// </summary>
public sealed record VerificationSpec
{
    /// <summary>Workspace folder the hidden files are copied to once the agent's turn has ended.</summary>
    public const string HiddenDirectoryName = "__verify__";

    public IReadOnlyList<string> Args { get; init; } = [];

    public int TimeoutSeconds { get; init; } = 60;
}
