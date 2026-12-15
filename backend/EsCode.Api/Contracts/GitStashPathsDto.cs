namespace EsCode.Api.Contracts;

/// <summary>Files stashed together under an optional name.</summary>
public sealed record GitStashPathsDto(
    string? WorkspacePath,
    List<string> Paths,
    string? Message = null,
    string? WorkspaceId = null,
    string? RootId = null) : IRootTargetDto;
