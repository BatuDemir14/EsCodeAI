namespace EsCode.Api.Contracts;

public sealed record GitRemoteDto(string? WorkspacePath, string RemoteUrl, string? WorkspaceId = null, string? RootId = null) : IRootTargetDto;
