namespace EsCode.Api.Contracts;

/// <summary>
/// Adds a hook to the user's (<c>user</c>) or a project's (<c>workspace</c>) hook file, or replaces the hook with
/// <see cref="ReplaceKey"/>. <see cref="Env"/> is passed through unchanged by the editor.
/// </summary>
public sealed record HookEntrySaveDto(
    string Source,
    string? WorkspaceRoot,
    string? ReplaceKey,
    string Event,
    string? Matcher,
    string Command,
    IReadOnlyList<string>? Args,
    bool Shell,
    string? Cwd,
    int? TimeoutSeconds,
    IReadOnlyDictionary<string, string>? Env);
