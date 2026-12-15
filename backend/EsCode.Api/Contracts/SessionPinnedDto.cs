namespace EsCode.Api.Contracts;

/// <summary>Body of <c>PUT /api/chat/sessions/{id}/pinned</c> (issue #60).</summary>
public sealed record SessionPinnedDto(bool Pinned);
