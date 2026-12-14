namespace EsCode.Api.Contracts;

public sealed record GenerateCommitMsgDto(
    string? WorkspacePath,
    string? ProviderId,
    string? ModelId,
    string? WorkspaceId = null,
    string? RootId = null) : IRootTargetDto;
