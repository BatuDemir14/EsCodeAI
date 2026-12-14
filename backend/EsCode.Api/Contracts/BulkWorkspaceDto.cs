namespace EsCode.Api.Contracts;

public sealed record BulkWorkspaceDto(string? WorkspacePath, string? WorkspaceId = null, string? RootId = null) : IRootTargetDto;
