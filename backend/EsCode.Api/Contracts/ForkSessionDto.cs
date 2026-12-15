namespace EsCode.Api.Contracts;

/// <summary>Body of <c>POST /api/chat/sessions/{id}/fork</c>: the user message the new session starts at (issue #60).</summary>
public sealed record ForkSessionDto(string? MessageId);
