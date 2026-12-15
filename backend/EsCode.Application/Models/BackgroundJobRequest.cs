namespace EsCode.Application.Models;

/// <summary>
/// Starts a background job (<c>POST /api/agents/jobs</c>). <paramref name="RootId"/> picks the root of a multi-root
/// workspace (required there). Only <c>worktree</c> isolation is supported. <paramref name="PermissionMode"/> is the
/// permission mode the job runs in (issue #55); null uses the settings default.
/// </summary>
public sealed record BackgroundJobRequest(
    string Prompt,
    string? ModeId,
    string? ProviderId,
    string? Model,
    string? WorkspaceId,
    string? RootId,
    string? Isolation = "worktree",
    string? PermissionMode = null);
