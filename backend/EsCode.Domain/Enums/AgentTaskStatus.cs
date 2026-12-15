namespace EsCode.Domain.Enums;

public enum AgentTaskStatus
{
    Pending = 0,
    Running = 1,
    WaitingForApproval = 2,
    Paused = 3,
    Completed = 4,
    Failed = 5,
    Cancelled = 6,

    /// <summary>A background job waiting for a free slot (see <see cref="Entities.AppSettings.MaxParallelSubAgents"/>).</summary>
    Queued = 7,

    /// <summary>A background job that was running or queued when the app stopped; its worktree is kept for review.</summary>
    Interrupted = 8
}
