namespace EsCode.Api.Contracts;

/// <summary>Removes the hook with <see cref="Key"/> from the user's (<c>user</c>) or a project's (<c>workspace</c>) hook file.</summary>
public sealed record HookEntryDeleteDto(string Source, string? WorkspaceRoot, string Key);
