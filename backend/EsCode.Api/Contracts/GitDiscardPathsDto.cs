namespace EsCode.Api.Contracts;

/// <summary>Files whose changes are discarded; untracked ones are deleted only with <c>DeleteUntracked</c>.</summary>
public sealed record GitDiscardPathsDto(
    string? WorkspacePath,
    List<string> Paths,
    bool DeleteUntracked = false,
    string? WorkspaceId = null,
    string? RootId = null) : IRootTargetDto;
