namespace EsCode.Api.Contracts;

/// <summary>Body of <c>POST /api/agents/jobs/{id}/merge</c>: <c>squash</c> makes one commit instead of a merge commit.</summary>
public sealed record BackgroundJobMergeDto(bool Squash = false);
