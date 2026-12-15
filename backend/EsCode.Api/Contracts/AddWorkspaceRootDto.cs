namespace EsCode.Api.Contracts;

/// <summary>Body of <c>POST /api/workspaces/{id}/roots</c>. The root name defaults to the folder name.</summary>
public sealed record AddWorkspaceRootDto(string Path, string? Name = null);
