namespace EsCode.Application.Models;

/// <summary>
/// One loaded <c>hooks.json</c>. A workspace file runs only while <see cref="Approved"/>: the user approved exactly
/// this content (<see cref="Fingerprint"/>), and any change to the file withdraws that approval.
/// </summary>
/// <param name="RootPath">Real path of the workspace root; null for the user's file.</param>
/// <param name="FilePath">Absolute path of the file.</param>
/// <param name="Fingerprint">SHA-256 over the root path and the raw file bytes.</param>
public sealed record HookFileStatus(
    string Source,
    string? RootPath,
    string FilePath,
    string Fingerprint,
    bool Approved,
    IReadOnlyList<HookDefinition> Hooks,
    IReadOnlyList<HookProblem> Problems);
