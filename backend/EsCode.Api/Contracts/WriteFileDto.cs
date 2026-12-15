namespace EsCode.Api.Contracts;

/// <summary>
/// Target is either <c>WorkspacePath</c> (a single folder) or <c>WorkspaceId</c> with an optional <c>RootId</c>;
/// without <c>RootId</c> the path is a <c>rootName:relative/path</c> address.
/// </summary>
public sealed record WriteFileDto(
    string? WorkspacePath,
    string Path,
    string Content,
    string? WorkspaceId = null,
    string? RootId = null);
