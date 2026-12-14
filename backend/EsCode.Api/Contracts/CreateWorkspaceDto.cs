namespace EsCode.Api.Contracts;

/// <summary>Body of <c>POST /api/workspaces</c>. The name defaults to the first folder's name.</summary>
public sealed record CreateWorkspaceDto(string? Name = null, List<string>? Paths = null);
