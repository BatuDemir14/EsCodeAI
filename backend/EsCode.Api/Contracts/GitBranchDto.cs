namespace EsCode.Api.Contracts;

public sealed record GitBranchDto(string? WorkspacePath, string BranchName, bool CreateNew, string? WorkspaceId = null, string? RootId = null) : IRootTargetDto;
