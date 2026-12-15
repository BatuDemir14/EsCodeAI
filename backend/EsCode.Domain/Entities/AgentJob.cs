using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class AgentJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? ParentJobId { get; set; }
    public string? SessionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string TaskPrompt { get; set; } = string.Empty;
    public string ModeId { get; set; } = "agent";
    /// <summary>Permission mode the job runs in (issue #55); null for chat turns and older jobs (then "ask").</summary>
    public string? PermissionMode { get; set; }
    public string ModelId { get; set; } = string.Empty;
    public AgentTaskStatus Status { get; set; } = AgentTaskStatus.Pending;
    public string ResultSummary { get; set; } = string.Empty;
    public List<string> Logs { get; set; } = new();
    public List<string> ModifiedFiles { get; set; } = new();
    public int TotalTokens { get; set; }
    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }

    // Background jobs (issue #18). Everything below stays at its default for chat turns and sub-agents.

    public JobIsolationMode Isolation { get; set; } = JobIsolationMode.None;

    /// <summary>Stored workspace and root the job was started for.</summary>
    public string? WorkspaceId { get; set; }
    public string? RootId { get; set; }
    public string? RootName { get; set; }

    /// <summary>The user's folder (the workspace root) and the top folder of its Git repository.</summary>
    public string? RootPath { get; set; }
    public string? RepositoryRoot { get; set; }

    /// <summary>Folder of the root inside the repository (<c>git rev-parse --show-prefix</c>), empty at the top.</summary>
    public string RootPrefix { get; set; } = string.Empty;

    /// <summary>The job's worktree (outside the user's folder, under the app data directory).</summary>
    public string? WorktreePath { get; set; }

    /// <summary>The worktree's administrative folder in the user's repository (<c>.git/worktrees/&lt;name&gt;</c>).</summary>
    public string? WorktreeGitDir { get; set; }
    public string? BranchName { get; set; }

    /// <summary>Commit the worktree was created from (the user's HEAD at start).</summary>
    public string? BaseCommit { get; set; }

    /// <summary>Tip of the job branch once its changes were committed; null while nothing was committed.</summary>
    public string? ResultCommit { get; set; }

    public JobReviewState ReviewState { get; set; } = JobReviewState.Open;

    /// <summary>True once the worktree (and, when ours to delete, the branch) are gone.</summary>
    public bool CleanedUp { get; set; }

    /// <summary>Why the job stopped early (turn stop reason, <c>time_limit</c>, <c>token_budget</c>), null otherwise.</summary>
    public string? StopReason { get; set; }

    /// <summary>The question the job is waiting on, if any.</summary>
    public AgentJobApproval? PendingApproval { get; set; }
}
