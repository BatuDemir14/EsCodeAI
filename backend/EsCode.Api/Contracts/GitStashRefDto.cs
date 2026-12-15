namespace EsCode.Api.Contracts;

/// <summary>One stash entry, by reference (<c>stash@{n}</c>).</summary>
public sealed record GitStashRefDto(string? WorkspacePath, string StashRef, string? WorkspaceId = null, string? RootId = null) : IRootTargetDto;
