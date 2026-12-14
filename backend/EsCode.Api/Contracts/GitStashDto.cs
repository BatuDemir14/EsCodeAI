namespace EsCode.Api.Contracts;

public sealed record GitStashDto(string? WorkspacePath, string? Message = null, string? WorkspaceId = null, string? RootId = null) : IRootTargetDto;
