namespace EsCode.Api.Contracts;

/// <summary>Several files of one repository (Git panel multi-select / section actions).</summary>
public sealed record GitPathsDto(string? WorkspacePath, List<string> Paths, string? WorkspaceId = null, string? RootId = null) : IRootTargetDto;
