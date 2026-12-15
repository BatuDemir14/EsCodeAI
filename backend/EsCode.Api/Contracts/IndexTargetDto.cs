namespace EsCode.Api.Contracts;

/// <summary>
/// Which code indexes a request is about: a single folder (<c>WorkspacePath</c>), or a stored workspace
/// (<c>WorkspaceId</c>): every root of it, or only <c>RootId</c>. <c>Force</c> re-extracts every file
/// instead of only the changed ones.
/// </summary>
public sealed record IndexTargetDto(string? WorkspacePath, string? WorkspaceId, string? RootId, bool Force = false);
