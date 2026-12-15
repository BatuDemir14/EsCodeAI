namespace EsCode.Api.Contracts;

/// <summary>Body of <c>PUT /api/chat/sessions/{id}/permission-mode</c>: ask, accept_edits or auto (issue #55).</summary>
public sealed record SessionPermissionModeDto(string Mode);
