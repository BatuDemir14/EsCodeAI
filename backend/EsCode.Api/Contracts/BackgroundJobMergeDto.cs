namespace EsCode.Api.Contracts;

/// <summary>
/// Body of <c>POST /api/agents/jobs/{id}/merge</c>: <c>squash</c> makes one commit instead of a merge commit;
/// <c>reviewedCommit</c> is the result the user reviewed (nothing is merged when the job's result differs).
/// </summary>
public sealed record BackgroundJobMergeDto(bool Squash = false, string? ReviewedCommit = null);
