namespace EsCode.Api.Contracts;

/// <summary>Body of <c>PUT /api/chat/sessions/{id}/title</c> (issue #60).</summary>
public sealed record SessionTitleDto(string? Title);
