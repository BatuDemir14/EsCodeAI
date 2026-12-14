namespace EsCode.Api.Contracts;

public sealed record GitCommitDto(string? WorkspacePath, string Message, string? WorkspaceId = null, string? RootId = null) : IRootTargetDto;
