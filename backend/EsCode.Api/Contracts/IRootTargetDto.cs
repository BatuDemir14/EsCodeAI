namespace EsCode.Api.Contracts;

/// <summary>
/// The folder a request works on: either <c>WorkspacePath</c> (a single folder), or <c>WorkspaceId</c> with a
/// <c>RootId</c> (optional when the workspace has exactly one root).
/// </summary>
public interface IRootTargetDto
{
    string? WorkspacePath { get; }
    string? WorkspaceId { get; }
    string? RootId { get; }
}
