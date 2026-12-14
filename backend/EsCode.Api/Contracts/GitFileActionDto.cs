namespace EsCode.Api.Contracts;

public sealed record GitFileActionDto(string? WorkspacePath, string Path, string? WorkspaceId = null, string? RootId = null) : IRootTargetDto;
